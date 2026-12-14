#!/usr/bin/env bash
# Production deploy for learnaspire.dev: the API and Cosmos DB through `aspire deploy`, the
# replica cap, api.learnaspire.dev behind Cloudflare, the site on Static Web Apps, and the
# site's custom domains. Every step is idempotent, so rerun the whole script rather than
# individual commands.
#
#   export GITHUB_CLIENT_ID=... GITHUB_CLIENT_SECRET=... ACADEMY_JWT_KEY=... CLOUDFLARE_API_TOKEN=...
#   deploy/deploy.sh
#
# ACADEMY_JWT_KEY signs sign-in tokens. Make one once with `openssl rand -base64 48` and keep
# it; a new key signs everyone out, including the CLI.
#
# The Cloudflare token needs Zone:Read, DNS:Edit, Zone Settings:Edit, Zone WAF:Edit,
# Config Rules:Edit, Bot Management:Edit and SSL and Certificates:Edit on learnaspire.dev.
set -euo pipefail

SUBSCRIPTION_ID="${Azure__SubscriptionId:-29044b50-b4c6-4dc7-8a17-cad69868132a}"
RESOURCE_GROUP="${Azure__ResourceGroup:-aspire-academy}"
LOCATION="${Azure__Location:-eastus2}"
SWA_NAME="${SWA_NAME:-aspire-academy-site}"
SWA_LOCATION="${SWA_LOCATION:-eastus2}" # free Static Web Apps only run in a few regions
API_MAX_REPLICAS=1
CF_ZONE_NAME="learnaspire.dev"
APEX_DOMAIN="learnaspire.dev"
WWW_DOMAIN="www.learnaspire.dev"
API_DOMAIN="api.learnaspire.dev"
API_CERT_NAME="api-cloudflare-origin"
CF_API="https://api.cloudflare.com/client/v4"
UA="aspire-academy-deploy"

cd "$(dirname "$0")/.."
step() { printf '\n==> %s\n' "$*"; }
die() { printf 'error: %s\n' "$*" >&2; exit 1; }

WORKDIR=$(mktemp -d)
DEPLOYER_RULE_ADDED=false
ASPIRE_DEPLOY_STARTED=false
INGRESS_RESTRICTED=false
cleanup() {
  if $ASPIRE_DEPLOY_STARTED && ! $INGRESS_RESTRICTED; then
    echo "Reapplying the API's Cloudflare-only ingress before exiting" >&2
    restrict_ingress false || echo "warning: api may be reachable without Cloudflare; rerun deploy/deploy.sh" >&2
  elif $DEPLOYER_RULE_ADDED; then
    az containerapp ingress access-restriction remove -n api -g "$RESOURCE_GROUP" \
      --rule-name deployer -o none 2>/dev/null \
      || echo "warning: remove the 'deployer' access restriction on api by hand" >&2
  fi
  rm -rf "$WORKDIR"
}
trap cleanup EXIT

step "Checking prerequisites"
for tool in az aspire dotnet npm npx curl openssl jq; do
  command -v "$tool" >/dev/null || die "$tool is not installed"
done

# A missing secret would make Aspire prompt, or deploy an empty value over the live one.
missing=()
for name in GITHUB_CLIENT_ID GITHUB_CLIENT_SECRET ACADEMY_JWT_KEY CLOUDFLARE_API_TOKEN; do
  [[ -n "${!name:-}" ]] || missing+=("$name")
done
((${#missing[@]} == 0)) || die "export these first: ${missing[*]}"
((${#ACADEMY_JWT_KEY} >= 44)) || die "ACADEMY_JWT_KEY is too short; use openssl rand -base64 48"

az account set -s "$SUBSCRIPTION_ID"
state=$(az account show --query state -o tsv)
[[ "$state" == "Enabled" ]] || die "subscription $SUBSCRIPTION_ID is $state, not Enabled"
az account get-access-token -o none # warm the token cache for Aspire's short CLI timeout

# --- Cloudflare API helpers ---------------------------------------------------------

# cf METHOD PATH [JSON]: prints the response, fails on success=false.
cf() {
  local args=(-sS -X "$1" -H "Authorization: Bearer $CLOUDFLARE_API_TOKEN" -H 'Content-Type: application/json')
  [[ -n "${3:-}" ]] && args+=(--data "$3")
  local response
  response=$(curl "${args[@]}" "$CF_API$2")
  if [[ "$(jq -r '.success' <<<"$response" 2>/dev/null)" != true ]]; then
    printf 'Cloudflare %s %s failed: %s\n' "$1" "$2" \
      "$(jq -c '.errors' <<<"$response" 2>/dev/null || printf '%s' "$response")" >&2
    return 1
  fi
  printf '%s' "$response"
}

# cf_record TYPE NAME CONTENT PROXIED: creates or updates the record of that type.
cf_record() {
  local type=$1 name=$2 content=$3 proxied=$4 existing id body
  existing=$(cf GET "/zones/$CF_ZONE_ID/dns_records?name=$name&per_page=100")
  if [[ "$type" == CNAME ]]; then
    # A CNAME can't share its name with address records.
    for id in $(jq -r '.result[] | select(.type == "A" or .type == "AAAA") | .id' <<<"$existing"); do
      cf DELETE "/zones/$CF_ZONE_ID/dns_records/$id" >/dev/null
    done
  fi
  id=$(jq -r --arg t "$type" '[.result[] | select(.type == $t)][0].id // empty' <<<"$existing")
  body=$(jq -nc --arg t "$type" --arg n "$name" --arg c "$content" --argjson p "$proxied" \
    '{type: $t, name: $n, content: $c, proxied: $p, ttl: 1}')
  if [[ -n "$id" ]]; then
    cf PUT "/zones/$CF_ZONE_ID/dns_records/$id" "$body" >/dev/null
  else
    cf POST "/zones/$CF_ZONE_ID/dns_records" "$body" >/dev/null
  fi
  echo "  $type $name -> $content (proxied: $proxied)"
}

# cf_rule PHASE RULE_JSON: replaces the rule with the same ref in the phase entrypoint and
# leaves any other rules alone.
cf_rule() {
  local phase=$1 rule=$2 current rules code
  # The PUT below replaces the whole phase, so a failed read must stop the script, not look like an
  # empty phase. Only a 404 (no entrypoint yet) means there's nothing to keep.
  code=$(curl -sS -o "$WORKDIR/ruleset.json" -w '%{http_code}' \
    -H "Authorization: Bearer $CLOUDFLARE_API_TOKEN" "$CF_API/zones/$CF_ZONE_ID/rulesets/phases/$phase/entrypoint")
  case "$code" in
    200) current=$(cat "$WORKDIR/ruleset.json") ;;
    404) current='{"result":{"rules":[]}}' ;;
    *) die "couldn't read Cloudflare $phase rules (HTTP $code): $(cat "$WORKDIR/ruleset.json")" ;;
  esac
  rules=$(jq -c --argjson rule "$rule" \
    '[(.result.rules // [])[] | select(.ref != $rule.ref) | del(.version, .last_updated)] + [$rule]' \
    <<<"$current")
  cf PUT "/zones/$CF_ZONE_ID/rulesets/phases/$phase/entrypoint" "{\"rules\":$rules}" >/dev/null
  echo "  $phase: $(jq -r '.description' <<<"$rule")"
}

# --- Cloudflare zone settings (before anything is proxied) ----------------------------

step "Configuring Cloudflare zone $CF_ZONE_NAME"
CF_ZONE_ID=$(cf GET "/zones?name=$CF_ZONE_NAME" | jq -r '.result[0].id // empty')
[[ -n "$CF_ZONE_ID" ]] || die "the token can't see zone $CF_ZONE_NAME"
# Static Web Apps certificates come from DigiCert.
caa=$(cf GET "/zones/$CF_ZONE_ID/dns_records?type=CAA&per_page=100" | jq -r '.result[].content')
if [[ -n "$caa" && "$caa" != *digicert.com* ]]; then
  die "CAA records don't allow digicert.com, which Static Web Apps needs: $caa"
fi

# Static Web Apps renews its certificates by checking the domain resolves to it, which a
# proxied record hides, so the site uses Full: still encrypted, and a lapsed renewal can't
# take it down. The API has a Cloudflare Origin CA certificate, so it's strict.
cf_rule http_config_settings "$(jq -nc --arg a "$APEX_DOMAIN" --arg w "$WWW_DOMAIN" '{
  ref: "academy_site_ssl", description: "SSL Full for the Static Web Apps site",
  expression: "(http.host in {\"\($a)\" \"\($w)\"})",
  action: "set_config", action_parameters: {ssl: "full"}}')"
cf_rule http_config_settings "$(jq -nc --arg h "$API_DOMAIN" '{
  ref: "academy_api_ssl", description: "SSL Full (strict) for the API",
  expression: "(http.host eq \"\($h)\")",
  action: "set_config", action_parameters: {ssl: "strict"}}')"

# The free plan gets one rate limiting rule, counted per IP per data center over 10 seconds.
# A page makes a few API calls and `aspire-academy check` makes one, so this only trips on
# bursts. The API's own per-IP limits still apply behind it.
cf_rule http_ratelimit "$(jq -nc '{
  ref: "academy_api_ratelimit", description: "Rate limit /api/ and /auth/",
  expression: "(http.request.uri.path contains \"/api/\" or http.request.uri.path contains \"/auth/\")",
  action: "block",
  ratelimit: {characteristics: ["cf.colo.id", "ip.src"], period: 10,
    requests_per_period: 50, mitigation_timeout: 10}}')"

# Bot Fight Mode challenges every non-browser client, and on the free plan it can't be
# skipped per host, so it would lock out the aspire-academy CLI and MCP server. Block AI
# crawlers instead, and keep the browser integrity check on.
cf PUT "/zones/$CF_ZONE_ID/bot_management" '{"fight_mode":false,"ai_bots_protection":"block"}' >/dev/null
cf PATCH "/zones/$CF_ZONE_ID/settings/browser_check" '{"value":"on"}' >/dev/null
echo "  AI crawlers blocked, browser integrity check on"

# --- Azure ----------------------------------------------------------------------------

step "Ensuring resource group $RESOURCE_GROUP and Static Web App $SWA_NAME"
az group create -n "$RESOURCE_GROUP" -l "$LOCATION" -o none
if ! az staticwebapp show -n "$SWA_NAME" -g "$RESOURCE_GROUP" -o none 2>/dev/null; then
  az staticwebapp create -n "$SWA_NAME" -g "$RESOURCE_GROUP" --sku Free -l "$SWA_LOCATION" -o none
fi
SWA_HOST=$(az staticwebapp show -n "$SWA_NAME" -g "$RESOURCE_GROUP" --query defaultHostname -o tsv)
echo "Static Web Apps host: $SWA_HOST"

# The default hostname stays allowed so the site works before and during the DNS move.
CORS_ORIGINS="https://$APEX_DOMAIN,https://$WWW_DOMAIN,https://$SWA_HOST"

# Only Cloudflare (plus this machine, for the smoke checks) may reach the API directly, so nobody
# can go around the rate limit or spoof CF-Connecting-IP, which the API's own rate limiter keys
# on. `aspire deploy` drops these rules, so they go back on right after it, and the exit trap
# reapplies them if the script dies in between.
restrict_ingress() {
  local allow_deployer=$1 current_rules index=0 wanted=" " range stale
  current_rules=$(az containerapp ingress access-restriction list -n api -g "$RESOURCE_GROUP" -o json)
  set_restriction() {
    if [[ "$(jq -r --arg n "$1" '.[] | select(.name == $n) | .ipAddressRange' <<<"$current_rules")" != "$2" ]]; then
      az containerapp ingress access-restriction set -n api -g "$RESOURCE_GROUP" \
        --rule-name "$1" --ip-address "$2" --action Allow -o none
    fi
  }
  for range in $CF_RANGES; do
    index=$((index + 1))
    set_restriction "cloudflare-$index" "$range"
    wanted+="cloudflare-$index "
  done
  if $allow_deployer; then
    DEPLOYER_RULE_ADDED=true
    set_restriction deployer "$DEPLOYER_IP/32"
    wanted+="deployer "
  fi
  for stale in $(jq -r '.[].name' <<<"$current_rules"); do
    [[ "$wanted" == *" $stale "* ]] && continue
    az containerapp ingress access-restriction remove -n api -g "$RESOURCE_GROUP" --rule-name "$stale" -o none
  done
  echo "  $index Cloudflare ranges allowed"
}

CF_RANGES=$(curl -sS "$CF_API/ips" | jq -r '.result.ipv4_cidrs[]')
[[ -n "$CF_RANGES" ]] || die "couldn't fetch Cloudflare's IP ranges"
DEPLOYER_IP=$(curl -sS https://api.ipify.org)

step "Deploying the API and Cosmos DB with Aspire"
ASPIRE_DEPLOY_STARTED=true
# --clear-cache keeps Aspire from saving these secrets in its local deployment state, and
# from deploying a stale cached value after one of them is rotated.
env Azure__SubscriptionId="$SUBSCRIPTION_ID" Azure__ResourceGroup="$RESOURCE_GROUP" \
  Azure__Location="$LOCATION" Azure__CredentialSource=AzureCli \
  "Parameters__jwt-key=$ACADEMY_JWT_KEY" \
  "Parameters__github-client-id=$GITHUB_CLIENT_ID" \
  "Parameters__github-client-secret=$GITHUB_CLIENT_SECRET" \
  "Parameters__cors-origins=$CORS_ORIGINS" \
  aspire deploy --apphost apphost.cs --non-interactive --clear-cache --nologo

step "Limiting API ingress to Cloudflare's IP ranges"
restrict_ingress true
INGRESS_RESTRICTED=true

step "Checking the API's replica limits"
# The AppHost sets 0-1. A portal edit or a changed Aspire default would quietly undo that,
# and the cap is what keeps the bill near zero.
scale=$(az containerapp show -n api -g "$RESOURCE_GROUP" \
  --query "[properties.template.scale.minReplicas, properties.template.scale.maxReplicas]" -o tsv | tr '\t\n' '  ' | xargs)
if [[ "$scale" != "0 $API_MAX_REPLICAS" ]]; then
  az containerapp update -n api -g "$RESOURCE_GROUP" \
    --min-replicas 0 --max-replicas "$API_MAX_REPLICAS" -o none
  echo "api replicas were [$scale], now [0 $API_MAX_REPLICAS]"
else
  echo "api replicas: 0-$API_MAX_REPLICAS"
fi

API_FQDN=$(az containerapp show -n api -g "$RESOURCE_GROUP" \
  --query properties.configuration.ingress.fqdn -o tsv)
[[ -n "$API_FQDN" ]] || die "api has no ingress FQDN"

# Aspire's generated ingress has no custom domains or IP rules, so each deploy drops them.
# Like the replica check, this reapplies them after every aspire deploy.
step "Putting the API behind Cloudflare at $API_DOMAIN"
API_ENV_ID=$(az containerapp show -n api -g "$RESOURCE_GROUP" --query properties.managedEnvironmentId -o tsv)
API_ENV=${API_ENV_ID##*/}

# Managed certificates can't be issued or renewed behind a proxy, so the API uses a
# 15-year Cloudflare Origin CA certificate, which Full (strict) trusts.
cert_found=$(az containerapp env certificate list -g "$RESOURCE_GROUP" -n "$API_ENV" \
  --certificate "$API_CERT_NAME" --query '[0].name' -o tsv 2>/dev/null || true)
if [[ -z "$cert_found" ]]; then
  openssl req -new -newkey rsa:2048 -nodes -subj "/CN=$API_DOMAIN" \
    -keyout "$WORKDIR/api.key" -out "$WORKDIR/api.csr" 2>/dev/null
  cf POST /certificates "$(jq -nc --arg h "$API_DOMAIN" --rawfile csr "$WORKDIR/api.csr" \
    '{hostnames: [$h], requested_validity: 5475, request_type: "origin-rsa", csr: $csr}')" \
    | jq -r '.result.certificate' >"$WORKDIR/api.pem"
  pfx_password=$(openssl rand -hex 16)
  openssl pkcs12 -export -inkey "$WORKDIR/api.key" -in "$WORKDIR/api.pem" -out "$WORKDIR/api.pfx" \
    -passout "pass:$pfx_password" -certpbe PBE-SHA1-3DES -keypbe PBE-SHA1-3DES -macalg sha1
  az containerapp env certificate upload -g "$RESOURCE_GROUP" -n "$API_ENV" \
    --certificate-name "$API_CERT_NAME" --certificate-file "$WORKDIR/api.pfx" \
    --password "$pfx_password" -o none
  echo "  uploaded Origin CA certificate $API_CERT_NAME"
fi

verification_id=$(az containerapp env show --ids "$API_ENV_ID" \
  --query properties.customDomainConfiguration.customDomainVerificationId -o tsv)
cf_record TXT "asuid.$API_DOMAIN" "$verification_id" false
bound_cert=$(az containerapp hostname list -n api -g "$RESOURCE_GROUP" \
  --query "[?name=='$API_DOMAIN'].certificateId | [0]" -o tsv 2>/dev/null || true)
if [[ "$bound_cert" != */certificates/"$API_CERT_NAME" ]]; then
  # Binding checks that the CNAME points at the app, which a proxied record hides.
  # Bind with it DNS-only, then turn the proxy back on.
  cf_record CNAME "$API_DOMAIN" "$API_FQDN" false
  bound=false
  for _ in $(seq 1 20); do
    if az containerapp hostname bind -n api -g "$RESOURCE_GROUP" --environment "$API_ENV" \
      --hostname "$API_DOMAIN" --certificate "$API_CERT_NAME" -o none 2>"$WORKDIR/bind.log"; then
      bound=true
      break
    fi
    echo "  bind not accepted yet (DNS may still be cached), retrying in 30s"
    sleep 30
  done
  $bound || die "couldn't bind $API_DOMAIN: $(cat "$WORKDIR/bind.log")"
fi
cf_record CNAME "$API_DOMAIN" "$API_FQDN" true

step "Building the site against https://$API_DOMAIN"
(cd site && npm ci --no-audit --no-fund && PUBLIC_API_URL="https://$API_DOMAIN" npm run build)

step "Deploying the site to Static Web Apps"
SWA_TOKEN=$(az staticwebapp secrets list -n "$SWA_NAME" -g "$RESOURCE_GROUP" \
  --query properties.apiKey -o tsv)
# The SWA CLI is pinned in deploy/package-lock.json, so a deploy never runs whatever npx resolves today.
(cd deploy && npm ci --no-audit --no-fund --silent)
deploy/node_modules/.bin/swa deploy site/dist \
  --deployment-token "$SWA_TOKEN" --env production

step "Smoke checking"
status() { curl -s -o /dev/null -w '%{http_code}' --max-time 90 -A "$UA" "$@"; }
direct="https://$API_FQDN"
site=$(status "https://$SWA_HOST/")
lesson=$(status "https://$SWA_HOST/tracks/basics/01-meet-bazaar/")
curriculum=$(status "$direct/api/curriculum") # the first call may wake the API from zero
leaderboard=$(status "$direct/api/leaderboard/all-time")
devlogin=$(status -X POST -H 'Content-Type: application/json' -d '{"login":"smoke"}' "$direct/auth/dev")
cors=$(curl -s -o /dev/null -D - -X OPTIONS -A "$UA" -H "Origin: https://$APEX_DOMAIN" \
  -H 'Access-Control-Request-Method: GET' "$direct/api/me/" | tr -d '\r' \
  | awk -F': ' 'tolower($1) == "access-control-allow-origin" {print $2}')
echo "site=$site lesson=$lesson curriculum=$curriculum leaderboard=$leaderboard dev-login=$devlogin cors=[$cors]"
[[ "$site" == 200 ]] || die "site returned $site"
[[ "$lesson" == 200 ]] || die "lesson page returned $lesson"
[[ "$curriculum" == 200 ]] || die "/api/curriculum returned $curriculum"
[[ "$leaderboard" == 200 ]] || die "/api/leaderboard/all-time returned $leaderboard (can the API reach Cosmos DB?)"
[[ "$devlogin" == 404 ]] || die "dev login is reachable in production ($devlogin)"
[[ "$cors" == "https://$APEX_DOMAIN" ]] || die "the API doesn't allow CORS from https://$APEX_DOMAIN"

# This machine may still have the DNS-only answer from the bind cached.
for _ in $(seq 1 10); do
  edge=$(curl -s -o /dev/null -w '%{http_code} %header{server}' -A "aspire-academy/smoke" \
    "https://$API_DOMAIN/api/curriculum" || true)
  [[ "$edge" == "200 cloudflare" ]] && break
  sleep 30
done
echo "API through Cloudflare: $edge"
[[ "$edge" == "200 cloudflare" ]] || die "the API through Cloudflare returned [$edge]"

step "Binding the site's custom domains"
domain_status() {
  az staticwebapp hostname show -n "$SWA_NAME" -g "$RESOURCE_GROUP" --hostname "$1" \
    --query status -o tsv 2>/dev/null || true
}
# TXT validation proves ownership without pointing traffic at the site first. The record
# only moves to Static Web Apps once the domain is Ready.
bind_site_domain() {
  local host=$1 token="" status
  status=$(domain_status "$host")
  if [[ "$status" != Ready ]]; then
    az staticwebapp hostname set -n "$SWA_NAME" -g "$RESOURCE_GROUP" --hostname "$host" \
      --validation-method dns-txt-token --no-wait -o none 2>/dev/null || true
    for _ in $(seq 1 12); do
      token=$(az staticwebapp hostname show -n "$SWA_NAME" -g "$RESOURCE_GROUP" \
        --hostname "$host" --query validationToken -o tsv 2>/dev/null || true)
      [[ -n "$token" ]] && break
      sleep 10
    done
    [[ -n "$token" ]] || die "Static Web Apps didn't issue a validation token for $host"
    cf_record TXT "_dnsauth.$host" "$token" false
    for _ in $(seq 1 60); do
      status=$(domain_status "$host")
      [[ "$status" == Ready ]] && break
      [[ "$status" == Failed ]] && die "Static Web Apps failed to validate $host"
      sleep 20
    done
    [[ "$status" == Ready ]] || die "$host still isn't Ready after 20 minutes ($status); rerun later"
  fi
  # Cloudflare flattens the apex CNAME. The proxy goes on only after validation.
  cf_record CNAME "$host" "$SWA_HOST" true
}
bind_site_domain "$WWW_DOMAIN"
bind_site_domain "$APEX_DOMAIN"

for host in "$APEX_DOMAIN" "$WWW_DOMAIN"; do
  served=""
  for _ in $(seq 1 10); do
    served=$(status "https://$host/")
    [[ "$served" == 200 ]] && break
    sleep 30
  done
  echo "https://$host/: $served"
  [[ "$served" == 200 ]] || die "https://$host/ returned $served"
done

step "Done"
echo "Site: https://$APEX_DOMAIN  API: https://$API_DOMAIN"

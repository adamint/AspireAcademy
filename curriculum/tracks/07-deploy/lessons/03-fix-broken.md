---
title: Fix a worker that loses its connection when published
order: 3
challenge: deploy-fix-broken
---

Bazaar can accept an order even if the worker isn't processing anything. The API only waits for RabbitMQ to confirm the publish, then returns `202 Accepted`. In this starter, the worker works under `aspire run`, but the Compose file doesn't give it a broker connection. A green local run won't tell you that.

## Start with what the worker reads

Open `Bazaar.Worker/Program.cs`. The worker asks for a named connection at startup:

```csharp
builder.AddRabbitMQClient("messaging");
```

In Compose, look for `ConnectionStrings__messaging` on the `worker` service. Compare it with the same entry on `api`. The broker is present and the API has a connection to it. If the worker is missing that one entry, changing the broker port or the queue name would send you in the wrong direction. `localhost` wouldn't help either: inside the worker container, it points back at the worker.

## Check what runs in each mode

`aspire run` evaluates the AppHost in run mode. `aspire publish` evaluates it in publish mode and gives the target a model to turn into artifacts. Scan `AppHost.cs` for conditions on `builder.ExecutionContext`. Ask whether each condition controls a local convenience or something a service actually needs to run. A broker connection is in the second group.

The worker has a wait for RabbitMQ. That's why it's easy to skim the AppHost and think the worker is already wired up. A wait describes startup order. A reference supplies the connection. Keep both, and follow the pattern used by the API so Aspire can provide the right connection in each environment. You shouldn't have to change `OrderWorker.cs`.

I like to keep the before and after output in separate folders here. The diff should be small. If the proposed fix changes how the API connects, or publishes a new RabbitMQ port, it isn't fixing the missing worker setting in isolation. See [RabbitMQ hosting](https://aspire.dev/integrations/messaging/rabbitmq/rabbitmq-host/).

## Try it

From outside your previous workspace, start a fresh copy. Switching in place won't overwrite your AppHost with the broken starter.

```bash
aspire-academy start deploy-fix-broken --dir bazaar-deploy-repair
cd bazaar-deploy-repair
aspire publish -o ./compose-before
```

After repairing the AppHost, run `aspire publish -o ./compose-after`. Check that both `api` and `worker` now have `ConnectionStrings__messaging`. For a local smoke test, run `aspire run`, copy the API URL from the dashboard, and send an order:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":1}'
```

Set `API_URL` to that copied URL before running `curl`. Look for the returned order ID in the worker's logs. Stop the run and use `aspire-academy check` to verify the model in publish mode. You don't need to deploy the stack to catch this bug.

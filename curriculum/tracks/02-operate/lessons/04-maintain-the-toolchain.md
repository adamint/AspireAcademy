---
title: Update the CLI or the AppHost?
order: 4
xp: 20
---

Do this in a disposable copy of the workspace, not your graded copy. In `Bazaar.AppHost/Bazaar.AppHost.csproj`, set both `Aspire.Hosting.*` package versions to `17.0.0` to reproduce an older checkout. Run this from the copy:

```bash
aspire --version
aspire doctor
aspire docs search "aspire update"
aspire update
```

Check which AppHost and package versions the update proposes before accepting. Your feed might offer a version newer than `17.0.1`; don't take that change into the graded workspace. Compare the project file before and after the update, then rerun `aspire --version`. The AppHost can move forward without changing the executable that launched the update.

<div class="predict">

**Predict:** The AppHost is on `17.0.1`, but your shell still resolves a `17.0.0` CLI. Would another project update fix an unavailable CLI flag?

<details><summary>Check your answer</summary>

No. The executable parses its own flags. Run that command with `--help` to test what your CLI supports and check which executable your shell resolves. A patch difference is a clue, not proof of incompatibility.

</details>
</div>

### Find the mismatch before changing versions

| What failed? | What to check |
| --- | --- |
| The shell can't find `aspire`, or a flag is unknown before the AppHost starts. | Resolve the binary (`command -v aspire` or `Get-Command aspire` in PowerShell). Compare `aspire --version` and the command's help to the docs. [`aspire update --self`](https://aspire.dev/reference/cli/commands/aspire-update/) is for the installed CLI; follow the update instructions for the installation method it reports. If the repo pins a CLI through a tool manifest or package manager, restore or install the pinned tool and make sure you're invoking it. |
| The AppHost fails to restore or compile, or a method in an example is missing. | Check `dotnet --info`, the project's target framework, Aspire package versions, and the restore feed. `aspire doctor` diagnoses local prerequisites; updating the CLI doesn't retarget the project or install an SDK. Use `aspire update` in the intended AppHost to update project dependencies. |
| The AppHost starts but the resource list or logs don't match the workspace. | Check the selected AppHost with `aspire ps` and pass `--apphost` to the inspection command if needed. Don't change package versions to fix selection. Capture the first failing command and exact versions before trying another change. |

[`aspire add`](https://aspire.dev/reference/cli/commands/aspire-add/) adds a hosting integration dependency, not a running resource. In the copy, try `aspire add postgres`. Inspect which project got the package reference, then compare `aspire describe` after launching that copy. No database should appear just from adding the package; the next track models one. Stop the copy's AppHost and return to the graded workspace.

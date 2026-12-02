# Package vulnerability audit — dev100 (build 105), 2026-11-30

## What was executed

    dotnet list MostaqlK.Web.slnx package --vulnerable --include-transitive

Result: `web-solution.txt` in this folder — every project in the web solution
(`MostaqlK.Admin`, `MostaqlK.Engine`, `MostaqlK.Admin.Tests`, `MostaqlK.E2E`, `MostaqlK.Engine.Tests`,
`CrashPathTests`, `DbMigrationTests`, `ParserTests`) reports **no vulnerable packages given the current
sources**. Source used: `https://api.nuget.org/v3/index.json` (the only configured feed).

Earlier, narrower evidence for the Admin project alone: `../phase2-admin-vulnerability.log`.

## What could not be executed on this machine

    dotnet list MostaqlK.csproj package --vulnerable --include-transitive -f net10.0-windows10.0.19041.0

fails during restore with `NETSDK1147: To build this project, the following workloads must be
installed: android` — the desktop project is multi-targeted and `dotnet list` restores the whole
`TargetFrameworks` set before evaluating the framework filter. No MAUI workload set is installed here.

Indirect evidence for the Windows channel instead: the dev100 `dotnet build MostaqlK.csproj -f
net10.0-windows10.0.19041.0 -c Release` runs report **0 warnings**, and .NET's built-in NuGet audit
surfaces vulnerable transitive packages as `NU190x` warnings during restore. Absence of those warnings
means the Windows target's graph raised no advisory; it is weaker than an explicit `dotnet list`
report, and it is recorded as such rather than claimed as a passed audit.

To close the gap on a machine with the workloads installed:

    dotnet workload restore
    dotnet list MostaqlK.csproj package --vulnerable --include-transitive -f net10.0-windows10.0.19041.0

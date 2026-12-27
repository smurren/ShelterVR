# Isolated launcher lifecycle

Run each suite in a fresh x64 Windows PowerShell 5.1 shell from the checkout root.

~~~powershell
& .\tests\lifecycle\Test.ps1
& .\tests\readiness\Test.ps1
& .\tests\release.ps1
~~~

The last suite reads only the stock and prepared text inventories from the standalone source input folder. When testing from the development checkout, pass -ManifestRoot with the path to that folder if the sibling source checkout is unavailable.

## What runs

The lifecycle fixture checks the reviewed launcher source digest before extracting the original Libraries, Discover, Closed, StartInfo, SteamVRNotReady, Ready, PrepareStart, Play, Route and Main code and the maintenance click delegate. A changed digest requires reviewing the extracted ranges and isolation before changing the pin. The fixture compiles those fragments into a temporary test library with the Framework compiler. It has no full Portable class, SteamVR loader, Windows Forms UI, game files or launcher payload. Never include fixture files in launcher inputs.

The pinned Portable.CheckRuntime method, production observer and selector run with the observer's process alias bound to FakeProcess. No process discovery or real launch is possible through the fixture callbacks. The test uses the Framework ProcessStartInfo data object. It checks the exact readiness key, working directory, game executable, profile, log, plug-in and loader paths and shell setting at the fake launch boundary. It checks an exact ordered callback trace, return status, failure cause and disposal. The Phase 2 suite separately compares the selector to PowerShell.

Models supply Steam registry and filesystem responses, selection, focus, current-user folder, install and uninstall, profile, session, lock acquisition, error reporting, maintenance form events and child lifetime. The fake readiness callback additionally injects empty and mismatched returns to exercise Play's independent guard. These tests establish branch and call behavior. They cannot establish real mutex contention, OS permissions, save preservation, real window behavior, physical readiness or child process behavior. The handle disposal trace records Dispose, without asserting an actual kernel lock release.

## Acceptance matrix

| Cases | Expected behavior |
|---|---|
| Stable, manual selection, cancel | Discover or browse, launch exactly once on success, no capture or preparation after cancellation |
| Duplicate, abandoned lock, already running, competing game during preparation | Refuse busy lock, tolerate abandoned lock, dispose every matching process wrapper and refuse either game conflict |
| Inaccessible start time before preparation, inaccessible session on recheck, enumeration failure at either check, installation, profile and session failures | Stop at the failing operation, no launch |
| Empty initial key, one tick restart, lost compositor, mismatched second result | Cancel before launch with a readiness warning. The original empty-key guard runs after preparation and short-circuits the recheck |
| Failed start, early focus handoff exit, failed wait, nonzero game exit | No duplicate start, tolerate the handoff exception, wait and check exit when possible, dispose created child on success and failure |
| Command-line install, removal, invalid arguments | No readiness checks, invalid input fails before lock acquisition |
| Maintenance repair, removal, declined removal, failed repair | No readiness checks or gameplay. Handler reports repair failure internally, so the enclosing simulated UI route still returns zero |

## Release integrity and remaining gates

The inert release suite pins both reference manifests and checks the 57 stock, 71 prepared and 14 added entries. It uses placeholder bytes for executable resources. The 18-resource contract excludes the development readiness script. The inventory suite checks independent approval of the source pair, reference, deployment and resource inputs. The release suite rejects the former script resource and verifies the eight-file archive contract.

For clean qualification use a fresh standard-user Windows environment with normal protections, trusted tools and no project exclusions. Require a frozen clean public revision, reviewed export comparison, verified tool and dependency origins, recorded compiler identities, independent package review and preserved evidence. On a trusted SDK host verify the pinned Mono.Cecil 0.11.6 NuGet package with `dotnet nuget verify mono.cecil.0.11.6.nupkg --all --verbosity detailed`. Retain SDK version, output, exit code, signer, timestamp, chain and revocation results. The earlier generic Windows chain error remains unresolved. A digest match alone is insufficient. Stop on trust failures or security detections. No trust exceptions, submissions or security changes are part of this fixture.

## Acceptance boundary

The fixture checks the process queries and disposal for each synthetic check. It never loads a player build. Separately verify compiled resource names and bytes, upgrade, interrupted swap recovery, repair, removal, profile isolation and unchanged original files before owner-operated runtime checks. No release clearance follows from synthetic tests.

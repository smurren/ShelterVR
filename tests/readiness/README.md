# SteamVR readiness regression tests

This directory is outside the launcher source lists. Run `& .\tests\readiness\Test.ps1` from the repository root in a fresh x64 Windows PowerShell 5.1 session. The .NET Framework 4.x compiler builds two temporary class libraries with warnings as errors. Only the second library, linked to FakeProcess through a test-only type alias substitution, is loaded. The script removes its temporary files. The PowerShell reference supplies only Select-ReadyIdentity. No process discovery, SteamVR runtime or game files are required.

## Behavioral contract

ReadinessPolicy.Select consumes a snapshot. RuntimeObserver.Check captures a new one each time with ordinary System.Diagnostics.Process APIs. Dispose the current process wrapper and all enumerated wrappers. Read PID, session, UTC start ticks and exit status independently. Record getter failures as unknown fields with the underlying message. If enumeration fails, stop with the affected process name and original cause. Failure to read the caller session also stops the check.

* Require a positive current Windows session ID. This is the original interactive-session test. It does not check desktop focus, headset connectivity or SteamVR service health.
* Match process names case-insensitively. Ignore unrelated names. Evaluate vrserver, vrcompositor, vrmonitor and ShelterVRG2B in that order.
* First disregard confirmed exits, including stale rows with missing metadata. Then ignore ordinary runtime rows known to belong to other sessions even if their remaining fields are inaccessible.
* For remaining rows require a known session, confirmed live state, positive PID and positive UTC DateTime ticks. A single uncertain row blocks launch even alongside a valid instance. Require exactly one verified live instance of each runtime name in the caller session. Distinguish missing names, no eligible instance and duplicates.
* ShelterVRG2B competes across all sessions. A live or uncertain probe blocks launch. Only confirmed exits are harmless.
* Return the invariant ASCII identity in this exact order, with one space between fields and no trailing newline.

~~~text
2 vrserver=10/639000000000000010 vrcompositor=20/639000000000000020 vrmonitor=30/639000000000000030
~~~

An empty or null expectation accepts the first valid identity. On a valid later snapshot compare the whole expected identity exactly, including session, names, PID and every tick. Report metadata and cardinality errors before considering identity changes. Preserve per-name counts, row details, getter issues and combined refusal reasons. The C# caller receives the successful report through an out parameter. The PowerShell version writes it to the host. Failures carry the diagnostic in the exception.

## Regression evidence

The fixture checks independent expected decisions, the exact successful key and report, and the complete refusal message against Readiness.ps1. The 48 cases cover 13 successes and 35 refusals. They include reordering, stale and foreign rows, all three missing, duplicate, exited, replacement and one-tick PID-reuse scenarios, unknown fields, session changes, conflicting probes and multiple errors. Eleven synthetic observer cases check the two successful observations, restart, four individual getter failures, simultaneous failures, exit, enumeration failure and caller-session failure. Each checks query order and disposal.

Known boundary: both selectors accept a synthetic PID reused across different process names within one snapshot. LaunchIdentity.parse in src/g3/Event.h rejects non-distinct IDs. Preserve this native check. The synthetic selector case documents the existing division of responsibility. Actual Windows metadata access and message localization have no live coverage here. A valid snapshot can age before startup.

## Production integration

Both builds compile src/g6/Readiness.cs and Observer.cs into the launcher. The development script remains the independent comparison. Portable.CheckRuntime calls RuntimeObserver.Check directly. Launcher.Ready keeps detailed exceptions private and shows the existing SteamVR and headset guidance. Installation and maintenance skip readiness.

Play calls Ready("") after selection and focus capture, then prepares the copy and profile. StartInfo carries the original key in SHELTERVR_G3_ID. Play checks Closed and Ready(originalIdentity) again before starting the game. Plugin.cpp independently checks identity before OpenVR initialization. See the [isolated lifecycle tests](../lifecycle/README.md) for the synthetic launch boundary.

Preparation still uses hosted Windows PowerShell and Mono.Cecil. No additional player dependency is required.

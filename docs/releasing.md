# Releasing

Every release file (the MSI, and the CLI zip) is published with a signature beside it: `Marquee-0.1.0-x64.msi` and
`Marquee-0.1.0-x64.msi.sig`. Marquee's updater downloads both, checks the signature against the public key built into
Marquee, and only then runs the installer. A missing or wrong signature means nothing runs.

The updater finds the two files by name, so the names are fixed: the installer is `Marquee-<version>-x64.msi`, where
`<version>` is the release's tag without its `v` (the tag `v0.1.0` has `Marquee-0.1.0-x64.msi`), and its signature is
that name plus `.sig`. The tag is always `v` and three numbers, with no `-rc.1` or other suffix. A release that is a
draft or a prerelease, or lacks either file under those names, is never offered (`ReleaseFeed`).

The signature is ECDSA P-256 over the file's SHA-256, made with one private key that only the maintainer holds. There
is no Authenticode: a first install shows Windows SmartScreen's "unknown publisher" prompt, and updates are protected
by this signature instead. Authenticode can be added later without changing any of this.

The tool for all of it is `tools/Marquee.ReleaseTool`. It is not shipped. The scripts that run it are
`tools/new-signing-key.ps1`, `tools/sign-release.ps1` and `tools/publish-release.ps1`.

## The key

- The private key lives in a password-encrypted PEM file (AES-256, its key derived from the password with 600,000
  rounds of PBKDF2-SHA256). The key is never written to disk unencrypted. Signing asks for the password and decrypts
  the key in memory only.
- Two copies are kept, both outside any repository: one in the maintainer's password manager, in the same entry as
  the password, and one on the maintainer's PC. No other copies.
- The public half is `src/Marquee.Host/Updates/release-key.pub.pem`, built into every Marquee as a resource
  (`ReleaseKey`). A build trusts that key and no other.

## Before the key ceremony: the placeholder

Until the ceremony below, `release-key.pub.pem` holds a placeholder public key. Its private half was thrown away the
moment the pair was made, so nothing anyone has can sign for it, and no private key is committed anywhere: the tests
sign with keys they make in memory, and `ReleaseKeyTests` fails if a private key ever turns up in the repository.
Marquee knows the placeholder by its fingerprint (`ReleaseKey.IsPlaceholder`), and while it is built in the updater
installs nothing, whatever a signature says. Never publish a release built with the placeholder: build the release MSI
only after the key ceremony. Nothing stops `build.ps1` from packaging the placeholder, and `sign-release.ps1` would
sign such an MSI once the ceremony is done (the tool checks the key it signs with, not the key inside the MSI). Every
copy installed from it would then refuse every update, and its users would have to install the next release by hand.

## The key ceremony (once)

On the maintainer's PC, from the root of the repository:

1. Generate a password in the password manager (long and random) and save it in a new entry, "Marquee release signing
   key".
2. Make the key, outside the repository:

   ```powershell
   tools\new-signing-key.ps1 $HOME\marquee-release-key.pem
   ```

   It asks for the password twice, without showing it. It never overwrites an existing file, and it refuses a path
   inside a git work tree (this one or any other), so the key file can't be committed by mistake; `.gitignore` ignores
   `*.pem` too, all but `release-key.pub.pem`. It prints the public key and its fingerprint.
3. Replace the contents of `src/Marquee.Host/Updates/release-key.pub.pem` with the public key the tool printed (the
   `-----BEGIN PUBLIC KEY-----` block). Leave `ReleaseKey`'s placeholder fingerprint as it is: it is how a build that
   still carries the placeholder knows it has no release key.
4. Store `$HOME\marquee-release-key.pem` in the password manager entry: as an attachment, or as its text in the
   entry's notes if the password manager has no attachments. Add the fingerprint to the entry's notes.
5. Move `$HOME\marquee-release-key.pem` to its second location, a folder outside every repository, and check that
   copy and the password together work. The release tool is built from this working tree each time the scripts run
   it, so it now trusts the public key from step 3, as Marquee will: `sign` refuses any key file but that key's (and
   refuses to sign at all while the placeholder is built in), and `verify` checks against it when it is given no
   public key.

   ```powershell
   Set-Content $env:TEMP\scratch.txt 'key check'
   tools\sign-release.ps1 <second location>\marquee-release-key.pem $env:TEMP\scratch.txt
   dotnet run --project tools\Marquee.ReleaseTool -c Release -- verify $env:TEMP\scratch.txt
   Remove-Item $env:TEMP\scratch.txt, $env:TEMP\scratch.txt.sig
   ```

6. Save the password manager's copy to a temporary folder, check it the same way, then delete that temporary file.
   Keep the copy from step 5.
7. Run `dotnet test -c Release`. `ReleaseKeyTests` checks that the embedded key is the one in the file and that
   no private key file is left in the repository, and `IsPlaceholder` turns false on its own.
8. Commit `release-key.pub.pem`. From then on every build trusts only the new key.

## Building the installer

From the root of the repository, in Windows PowerShell or PowerShell 7:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File installer\check-msi.ps1 artifacts\Marquee-0.1.0-x64.msi
```

`build.ps1` publishes `marquee.exe` and `MarqueeTray.exe` self-contained for x64 (users need no .NET), stages them
with PresentMon, the example themes, `LICENSE` and `THIRD-PARTY-NOTICES.md` in `artifacts\staging`, checks that
`marquee.exe` runs from there, and builds `artifacts\Marquee-<version>-x64.msi` with WiX 5.0.2
(`installer\Marquee.Installer.wixproj`, which is not in `Marquee.sln`). That file name is the one the updater looks for.
The version is `<Version>` in `Directory.Build.props`, the only place it is set: change it there for a release.
After the MSI, it zips `artifacts\publish\cli` into `artifacts\marquee-<version>.zip`, with `marquee.exe` at the root.
`artifacts\` is ignored by git.

To try a local build on a PC that has a CI-built MSI of the same version installed, uninstall first (settings and
themes stay). Installing over it fails and rolls back with error 1603 when this PC's .NET SDK is older than CI's:
Windows Installer keeps the installed runtime files as newer, removes them with the old product, and `marquee.exe`
then can't start for the logon-task step. Releases come from CI, so they aren't affected.

`build.ps1` also checks the notices. Every staged file other than Marquee's own, the themes and PresentMon must be one
that `marquee.deps.json` or `MarqueeTray.deps.json` lists, and every NuGet package (or .NET runtime pack) those files
came from must be named in `THIRD-PARTY-NOTICES.md`, as must PresentMon's exe. Each package's own license and notices
files are copied into `licenses\<package>`, and Inter's `OFL.txt` into `licenses\Inter`, so they install with Marquee.
A new dependency stops the build until `THIRD-PARTY-NOTICES.md` names it with its license; it prints a `Notices:` line
for each package it found.

`check-msi.ps1` reads the built MSI's tables (installing nothing) and checks the version and the UpgradeCode, the files
(the license files included), the PATH entry, the shortcut, that no install folder can be set from the command line,
the custom actions with their conditions and order, the upgrade and downgrade rules, and that Windows Installer makes
nothing under `%ProgramData%` (`marquee task install` makes `%ProgramData%\Marquee` itself, safely).

CI's `installer` job (`.github/workflows/ci.yml`) also builds an older MSI from the same source with
`build.ps1 -Version 0.0.1` (checked with `check-msi.ps1 -Version 0.0.1`), and then `installer\test-install.ps1`
installs, upgrades, repairs, reinstalls a rebuild of the same version, refuses a downgrade and uninstalls for real on
the runner, checking the files, the PATH, the shortcut, the logon task, the permissions of `%ProgramData%\Marquee`,
that `INSTALLFOLDER` is ignored and what uninstalling leaves. It installs machine-wide, so it refuses to run anywhere
but a GitHub-hosted Actions runner. Its msiexec logs are the job's `install-logs` artifact, kept 14 days. Runs on main
and manual runs also upload the MSI as an `msi` artifact, kept 1 day; PR runs don't, to spare the account's Actions
storage. `-Version` is for that test only: a release's version is the one in `Directory.Build.props`.

WiX stays on 5.0.2: v6 adds the Open Source Maintenance Fee. WiX's validation (ICE) runs as part of the build; keep it
on. `build.ps1 -SkipValidation` exists only for a PC where the Windows Installer service can't run it: never build a
release with it.

## Hardware check before signing or publishing

Starting with 0.1.5, every release requires hardware evidence from an elevated terminal on the maintainer's PC.

### Identify the candidate

Use the exact candidate CLI by absolute path, never an older `marquee` found on PATH. For a workflow-built release,
extract the candidate CLI zip from that draft. Check any replacement candidate again. Only a capture from this PC
counts; CI results and fake-source tests don't.

Pass the maintainer's baseline file of expected keys as `-Expected`. Before the first sign-off, the maintainer reviews
it and adds every CPU, RAM, fan and GPU key confirmed on this PC. List only confirmed keys: the key reference lists
keys this hardware may not have.

### Capture and compare

From the checkout root, set `$candidate` to the absolute path of the candidate's built `marquee.exe` and `$baseline`
to the baseline file, then capture unassisted LHM followed by effective LHM plus fallback. See the
[README's CLI notes](../README.md#hardware-sensors) for `--primary-only` and `--keys-only`.

```powershell
New-Item -ItemType Directory -Force artifacts/hardware-check
& $candidate sensors --sensors lhm --primary-only --keys-only 1> artifacts/hardware-check/lhm.keys 2> artifacts/hardware-check/lhm.log
$lhmExit = $LASTEXITCODE
if ($lhmExit -ne 0) { throw "Unassisted LHM capture failed: $lhmExit" }
powershell -NoProfile -ExecutionPolicy Bypass -File tools/compare-hardware-keys.ps1 -Expected $baseline -Actual artifacts/hardware-check/lhm.keys
$lhmDiffExit = $LASTEXITCODE
if ($lhmDiffExit -eq 2) { throw "Invalid LHM evidence; recapture before continuing." }
if ($lhmDiffExit -eq 1) { Write-Warning "LHM keys are missing; review the comparison." }
if ($lhmDiffExit -notin @(0, 1)) { throw "Unexpected LHM comparison exit: $lhmDiffExit" }
& $candidate sensors --sensors lhm --keys-only 1> artifacts/hardware-check/effective.keys 2> artifacts/hardware-check/effective.log
$effectiveExit = $LASTEXITCODE
if ($effectiveExit -ne 0) { throw "Effective hardware capture failed: $effectiveExit" }
powershell -NoProfile -ExecutionPolicy Bypass -File tools/compare-hardware-keys.ps1 -Expected $baseline -Actual artifacts/hardware-check/effective.keys
$effectiveDiffExit = $LASTEXITCODE
if ($effectiveDiffExit -eq 2) { throw "Invalid effective evidence; recapture before continuing." }
if ($effectiveDiffExit -eq 1) { Write-Warning "Effective keys are missing; review the comparison." }
if ($effectiveDiffExit -notin @(0, 1)) { throw "Unexpected effective comparison exit: $effectiveDiffExit" }
& $candidate sensors --sensors hwinfo --no-claude-usage --raw 1> artifacts/hardware-check/hwinfo.raw.txt 2> artifacts/hardware-check/hwinfo.log
$hwinfoExit = $LASTEXITCODE
if ($hwinfoExit -ne 0) { throw "HWiNFO raw capture failed: $hwinfoExit" }
```

Check that the raw HWiNFO labels, units and devices match the fallback readings. See the
[comparison script header](../tools/compare-hardware-keys.ps1) for exit codes.
Windows PowerShell 5.1 redirects stdout as UTF-16; the script accepts that encoding as well as UTF-8.

### Resolve missing keys

Review newly reported keys for the baseline. Don't remove a missing key just to pass. Investigate missing LHM keys
even when fallback supplies them. Block publication for any unexplained loss; shipping with an explained LHM loss
needs working fallback and the maintainer's approval. An empty capture, an unavailable PC or hardware, or HWiNFO
failing to start is not a pass: fix the cause, capture again and repeat the comparisons.

### Check recovery

Use a disposable copy of the current theme that binds the same `gpu.temp` key.
Create this disposable config, with `sensors` set to the source under test:

```yaml
sensors: lhm
http: off
providers: { claude: off, claude_usage: off, codex: off, fps: off }
lconnect: { handover: off }
ring: off
updates: off
```

Use `lhm` to test automatic fallback or `hwinfo` to test HWiNFO alone.
Replace the placeholders below with the theme copy, config file and disposable frames folder:

```powershell
& $candidate run <theme-copy> --config <config> --sink <frames> --fps 1 --no-http --no-claude-usage --no-fps 1> run.log 2> run.err.log
```

For the fallback check, `gpu.temp` must be unavailable from LHM.
Inspect the frames and logs for these passing results:

- The display shows several changing temperature samples.
- The log reports fallback activation once for `gpu.temp`.
- The raw HWiNFO data has the correct labels and units for the intended card.
- Other LHM keys keep their fresh values.

Stop HWiNFO or disable shared memory while LHM still cannot supply the key.
The reading must expire within 5 seconds.
The warning follows after the 30-second grace period, so allow about 35 seconds in all.
Starting HWiNFO again must restore the display without a theme edit.
Restore the maintainer's original HWiNFO state afterward.
Do not take over the screen or edit the installed configuration.

Returning-LHM behavior may be covered with fake sources if the installed driver cannot recover safely. Observe
actual Windows driver versions at startup. If the GPU driver version changed since the last startup, note the log
line that reports it and any missing-GPU warning that mentions it. Do not install or downgrade a driver to force a
change.

### Record the decision

Keep raw captures and machine-specific evidence private. Before signing or publishing, the maintainer reviews
and records:

- Candidate version/revision and absolute path, plus baseline revision.
- Machine setup: Windows adapter versions, elevation, selected sources and HWiNFO/shared-memory state.
- Capture paths and capture/comparison exit codes, with missing or added keys and explanations.
- Recovery results and the release decision.

## Signing a release

1. Complete the [hardware check](#hardware-check-before-signing-or-publishing), then get the key file: the copy on
   the maintainer's PC, or one saved from the password manager.
2. Sign the release files:

   ```powershell
   tools\sign-release.ps1 D:\marquee-release-key.pem artifacts\Marquee-0.1.0-x64.msi artifacts\marquee-0.1.0.zip
   ```

   It refuses a key file that isn't the key built into Marquee (`release-key.pub.pem`) once it has the password, and
   signs nothing then. It writes `<file>.sig` beside each file and checks each signature with the public half as soon as
   it is written. It prints the key's fingerprint: compare it with the one in the password manager entry.
3. Upload each file together with its `.sig` to the GitHub release.
4. Delete any key file you saved from the password manager in step 1.

## Publishing a release

Complete the key ceremony first, and set `<Version>` in `Directory.Build.props` to the release version. Push the
matching tag, for example `v0.1.0`. The `release` workflow (`.github/workflows/release.yml`) checks that the tag matches
that version and runs `check-key`, which refuses the placeholder. It builds the MSI and CLI zip, writes `SHA256SUMS`
with their SHA-256 hashes, and uploads all three to a **draft** GitHub release. CI never holds the private key.

To rehearse the build before the ceremony, run the workflow manually with `dry_run` checked (the default). It permits
the placeholder and uploads the three files as a `release-dry-run` workflow artifact; it creates no release. Manual
runs with `dry_run` unchecked are refused: only a tag push creates a release draft. Never publish the rehearsal files.

Once the tag workflow succeeds, use a checkout of that tag on the maintainer's PC, with the .NET 8 SDK and GitHub CLI
installed and `gh` authenticated for this repository. Get the encrypted key from the maintainer's PC or the password
manager. Complete the [hardware check](#hardware-check-before-signing-or-publishing) using that draft's candidate
and record the maintainer's decision before running the following command, which signs and publishes:

```powershell
tools\publish-release.ps1 -Tag v0.1.0 -Key D:\marquee-release-key.pem
```

The script refuses a tag other than `v` and three numbers, and refuses a release that isn't a draft. It downloads the
MSI, zip and `SHA256SUMS` into a new temp folder, checks both hashes, then calls `sign-release.ps1`, which asks for the
password. Compare the printed key fingerprint with the password manager entry. It verifies each `.sig` against the
built-in public key, uploads the two signatures, publishes the draft and prints its URL. Any failed command, bad hash
or bad signature stops it before publication. The hashes detect changed downloads; the signatures protect updates.

The temp folder is printed and retained for inspection. Delete it when finished, and delete any key copy saved from
the password manager. If publishing stops after signatures were uploaded, inspect the draft
before retrying: the script deliberately refuses to overwrite existing signature assets.

## Checking a signature

```powershell
dotnet run --project tools\Marquee.ReleaseTool -c Release -- verify artifacts\Marquee-0.1.0-x64.msi
```

It reads `artifacts\Marquee-0.1.0-x64.msi.sig` and says whether it is good under the key built into Marquee
(`release-key.pub.pem`, which the tool is built with too). It needs no password. To check against another public key,
give its PEM file first: `verify <pub.pem> <file>`.

## If the key is lost or leaks

There is no way to rotate the key in place. Every installed Marquee trusts the one public key it was built with, and
only that key can sign an update it will accept.

- **Lost** (both copies, or the password): make a new key with the ceremony above and ship a release with the new
  public key built in. Installed copies can't verify that release, so they will refuse it, and every user has to
  download and install the new MSI by hand, once. The installer upgrades in place and keeps their themes, config and
  logs. Say so plainly in the release notes and the README.
- **Leaked** (the key file and its password, or a suspicion of it): the same, as soon as possible, and say why in the
  release notes. Until users reinstall, whoever has the key could sign an update their Marquee accepts, though they
  would still need to publish it as this repository's latest release for the updater to find it.

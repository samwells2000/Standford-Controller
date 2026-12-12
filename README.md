# Tempo

Desktop software for controlling **Stanford Research Systems DG645 digital delay generators** over
Ethernet, for Windows 10/11 and Linux (Debian, Ubuntu, Arch and other x86-64 distributions).

Save each instrument once under a name you choose ("Laser lab DG645", "Beamline trigger") and pick it
from a list, with no IP addresses to remember. Every setting the DG645 exposes over its remote
interface is on one of eight pages, and complete setups are kept in configuration files on your
computer, so the system can be put back exactly as it was whenever it is switched on.

*Tempo* stands for **T**iming & **E**vent **M**anager for **P**ulse **O**utputs.

![Delays page: channel table and timing diagram](docs/screenshots/delays.jpg)

## Download

Get the program from the [latest release](../../releases/latest):

| File | For |
| --- | --- |
| **`Tempo.exe`** | Windows 10 and 11. Keeps its files in `%APPDATA%\Tempo`. |
| **`Tempo-Portable.exe`** | Windows, run from a USB stick or shared folder. Keeps everything in a `Tempo-data` folder beside it. |
| **`tempo-dg645_<version>_amd64.deb`** | Debian and Ubuntu: `sudo apt install ./tempo-dg645_<version>_amd64.deb` |
| **`PKGBUILD`** | Arch Linux: put it in an empty folder and run `makepkg -si`. |
| **`Tempo-<version>-linux-x64.tar.gz`** | Any x86-64 Linux desktop: unpack, then `./install.sh` (or just run `./tempo-dg645`). |
| `Tempo-linux-x64`, `Tempo-Portable-linux-x64` | The bare Linux program, normal and portable (`chmod +x` after downloading). |
| **`Tempo-Quick-Reference.pdf`** | A two-sided quick reference card for new users, on one sheet of A4. Print it double-sided at actual size. In the program, **Help ▸ Quick reference card (PDF)** opens it in your web browser. |
| **`Tempo-Reference.md`** | The complete reference for that release: every window, control, setting, DG645 command, class and method, with tags and cross-references. Generated from the source by `tools/reference/generate.py`. |
| `Tempo-Verification-Record.md`, `Tempo-Test-Results.zip`, `Tempo-Dependencies.md` | The quality records of that release: every requirement with the result of its tests, the test results and code coverage, and every third-party component. See [Quality](#quality). |

Each program is a single self-contained file: the .NET runtime, the Avalonia user interface, the
renderer and the fonts are all inside, so there is nothing else to install. Windows SmartScreen may ask
for confirmation the first time because the program is not code-signed (**More info ▸ Run anyway**).

A new release is built automatically every time `main` changes (see
[How releases are made](#how-releases-are-made)).

## Features

* **Saved instruments.** Name, IP address or host name, port, timeout, location and notes. Add, edit,
  duplicate, reorder and remove; test the connection before saving.
* **Configurations and saved setups.** A configuration file (`*.tempo`) holds your instruments and,
  for each, its complete setup: delays, references, output levels, trigger, prescalers and burst.
  **Ctrl+S** saves the setup of every connected instrument; **Restore** puts a setup back. Open, save as
  and switch between configurations, one per experiment or lab; the last one reopens at startup.
* **Setup check on connect.** When an instrument with a saved setup connects, Tempo compares the two
  and, if they differ, lists what differs and asks whether to keep the instrument's settings or load
  the saved setup. The answer can be remembered per instrument, so a system can come up fully
  configured on its own.
* **Find instruments on the network**, or check a single address, and add one with a click.
* **Delays.** Channels A–H with reference channel and delay, step buttons, time from T0, and a timing
  diagram of the AB, CD, EF and GH pulses with widths and a hover read-out of exact edge times
  (repeated per cycle in burst mode). A label per channel, such as *Q-switch*, names what it drives.
  Values take units: `1.5 us`, `250 ns`, `2 ms`, `1e-6`.
* **All channels page.** Every channel of every connected instrument, with its label, delay and time
  from T0, a search box, and each instrument's timing diagram.
* **Outputs.** Amplitude, offset and polarity for T0, AB, CD, EF and GH in one table, with TTL and NIM
  presets and the resulting idle and pulse levels.
* **Trigger and burst.** Source, rate, threshold, inhibit, single-shot trigger, advanced triggering,
  holdoff, prescalers and phases; burst count, period, delay and T0 behaviour. In the single-shot
  external modes the trigger button reads **Arm**, then a green **Ready** (shown on every page and in
  the status bar) until the external edge has fired the shot.
* **Setups page.** Saved setup, `.dg645.json` setup files, the instrument's nine memory locations, and
  reset.
* **Heartbeat and alerts.** A connected instrument is checked every second. An alert bar shows at
  once if it stops answering, the connection drops, or it reports a fault: a PLL or rubidium unlock,
  or a changed timebase such as a lost external reference. The window also asks for attention, with
  an optional alert sound.
* **Status, interfaces and terminal.** Status registers with enable masks, error list, self test,
  auto calibration and timebase; every LAN, RS-232 and GPIB setting; a command terminal with history,
  error checking and a searchable command reference.
* **Communication log** of every command and reply, which can be copied or saved.
* **Audit trail** for quality systems such as ISO 9001. It records every change Tempo makes, with who,
  when, which instrument (name and serial number), the setting's old and new values and an optional
  reason. Records go in CSV files, one per computer per month, in a folder you choose. Records are digitally
  signed with a key only Tempo holds, so a record altered or removed outside Tempo shows up in the integrity check,
  and **Download…** saves the records on show as a tab-separated text file (**View ▸ Audit trail**).
* **Built-in user guide**: F1 opens it at the page you are on, with diagrams in both themes.
* **Greyed-out controls say why**: hover over one to see the reason, such as *Not connected*.
* **Demo instrument**: a simulated DG645 for trying everything without hardware.
* **Light, dark or system theme**, meeting WCAG AA contrast, with output colours validated to stay
  distinguishable with colour blindness. Every value written is read back, so the screen always shows
  what the instrument accepted.

## Screenshots

Rendered by the CI smoke test against the built-in simulated DG645.

![Dark theme with the timing diagram read-out](docs/screenshots/dark.jpg)

| | |
| --- | --- |
| ![Outputs](docs/screenshots/outputs.jpg) | ![Setups](docs/screenshots/setups.jpg) |
| Output levels with TTL and NIM presets | Saved setup, setup files and instrument memory |
| ![Setup check on connect](docs/screenshots/setup-question.jpg) | ![User guide](docs/screenshots/help.jpg) |
| The question asked when an instrument differs from its saved setup | The built-in user guide |

![All channels page listing the labelled channels of two connected instruments](docs/screenshots/all-channels.jpg)

The All channels page: every delay channel of every connected instrument with the label you gave it, and a search box to find one.

![Audit trail window with the integrity check](docs/screenshots/audit-trail.jpg)

The audit trail: every change with its old and new values, the reason given, and a check that no record has been altered.

## Documentation

* [`docs/USER-GUIDE.md`](docs/USER-GUIDE.md): the user guide, also built into the program (F1).
* [`docs/Tempo-Quick-Reference.pdf`](docs/Tempo-Quick-Reference.pdf): a two-sided A4 quick reference card,
  covering getting started and everyday tasks. Rebuild it from
  [`docs/quick-reference/`](docs/quick-reference/README.md) after changing the program.
* [`docs/DG645-Command-Reference.md`](docs/DG645-Command-Reference.md): the DG645 remote command set,
  parameters, status registers and error codes, and where each command appears in the program.
* [`docs/manuals/`](docs/manuals/README.md): the official Stanford Research Systems manual and data
  sheet. If the PDFs are not there yet, run the **Fetch DG645 manuals** workflow from the Actions tab
  (or `scripts\Download-Manuals.ps1`).

## Quality

Tempo is developed under a documented quality plan so that labs with an **ISO 9001:2015** quality management
system can use it as controlled software (following ISO/IEC/IEEE 90003, the guide to ISO 9001 for software). ISO 9001
certifies an organisation, not a program; [`docs/quality/`](docs/quality/README.md) maps each clause to what Tempo
provides and what stays with your own system.

* [Quality plan](docs/quality/QUALITY-PLAN.md): life cycle, document control, records, release criteria, suppliers.
* [Requirements and traceability](docs/quality/REQUIREMENTS.md): every requirement with the tests that verify it,
  checked on every build.
* [Risk register](docs/quality/RISK-REGISTER.md), [nonconformity and corrective action](docs/quality/NONCONFORMITY.md).
* [Site validation protocol](docs/quality/SITE-VALIDATION.md): the installation and operational qualification to
  carry out on your own DG645 before relying on a release, with a record form.

Report a problem with the **Nonconformity or bug** issue form, and propose a change with **Change request**.

> **Model number.** Stanford Research Systems' Ethernet-controlled delay generator is the **DG645**
> (there is no "DG465"). The older DG535 has no Ethernet interface.

## Building from source

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download), on Windows or Linux. It also
builds and runs on a Mac with `dotnet run`, for development only: there is no Mac release.

```sh
dotnet test                                    # unit, simulator and user-guide tests
dotnet run --project src/StanfordController.App
dotnet publish src/StanfordController.App -c Release -r win-x64   -o publish/win     # publish/win/Tempo.exe
dotnet publish src/StanfordController.App -c Release -r linux-x64 -o publish/linux   # publish/linux/Tempo
# add -p:PortableBuild=true for the portable variant
packaging/linux/build-packages.sh <version> publish/linux/Tempo dist    # .tar.gz, .deb and PKGBUILD
```

`Tempo --smoke-test <folder> [--headless]` runs the real program against the simulated instrument,
visits every page and dialog in both themes and at the minimum window size, saves a setup to a
configuration, writes screenshots to the folder, and exits with a non-zero code on any exception or
binding error. CI runs it on Windows, and on Linux (under a virtual X display).

### Project layout

| Path | Contents |
| --- | --- |
| `src/StanfordController.Core` | DG645 protocol: TCP transport, typed client for every command, settings snapshots and comparison, simulator, configuration files, network discovery. |
| `src/StanfordController.Presentation` | View models for every page and dialog, the user-guide reader, data folders and preferences; no UI framework dependency, fully unit-tested. |
| `src/StanfordController.App` | The Avalonia desktop application (builds `Tempo`): windows, pages, styles, timing diagram, help window, smoke test. |
| `tests/StanfordController.Tests` | Unit tests, simulator tests, real-socket tests and checks of the user guide. |
| `packaging/` | Linux desktop entry, install script, Debian package and Arch PKGBUILD builders. |
| `docs/` | User guide, command reference and official documents. |
| `docs/quality/` | Quality plan, requirements and traceability, risk register, nonconformity procedure, site validation. |
| `tools/quality/` | The traceability and dependency checks run by the build. |
| `.github/workflows/` | CI/release and manual-download workflows. |

## How releases are made

[`.github/workflows/build-and-release.yml`](.github/workflows/build-and-release.yml) runs for every pull
request and every push to `main`, on Windows and Linux: it builds, runs the tests,
publishes the normal and portable single-file programs, runs the UI smoke test on each, on Linux builds
the `.deb`, tarball and `PKGBUILD`. A Quality job checks that every requirement is traced to tests that exist
(`tools/quality/check_traceability.py`) and that no package has a known high or critical vulnerability
(`tools/quality/check_dependencies.py`). The programs are attached to each run as artifacts for 3 days.
The Linux job can run on your own Ubuntu server instead of GitHub's machines: see
[docs/SELF-HOSTED-RUNNER.md](docs/SELF-HOSTED-RUNNER.md).

On every push to **`main`** it also creates a GitHub Release named `v1.0.<number of commits on main>` with all of the
files above and a `SHA256SUMS.txt`, but only once every job has passed. Before publishing it writes the
verification record from both platforms' test results and stops if any test named in the requirements did not
run and pass. The newest Windows program is always at
`releases/latest/download/Tempo.exe`.

# Tempo risk register

| Document | QMS-TEMPO-04 |
| --- | --- |
| Owner | Maintainer |
| Approval | Merging a reviewed pull request into `main` |
| Revision | The Git history of this file |
| Review | With every change that adds or alters a *Critical* requirement, after every Critical or Major nonconformity, and at the management review (at least once a year) |

ISO 9001:2015 clause 6.1 asks for the risks to the conformity of the product to be identified and addressed, and
clause 8.3.3 d) for the consequences of failure to be a design input. This register lists what could go wrong with
Tempo in use, what controls it, and what risk is left.

**Severity** (S): 3 = a wrong timing or level reaches the instrument unnoticed, or a quality record is lost or
falsified undetected; 2 = work is delayed or must be repeated; 1 = inconvenience. **Likelihood** (L) without the
controls: 3 = likely, 2 = possible, 1 = unlikely. **Rating** = S × L; 6 or more needs controls verified by automated
tests, and site validation where the simulator cannot show the effect. **Residual** is the rating judged with the
controls in place.

Each control names the requirement in [REQUIREMENTS.md](REQUIREMENTS.md) that carries it, so the tests behind it
are traceable; the build checks that every requirement named here exists.

| ID | Hazard and cause | Effect | S | L | Rating | Controls | Residual |
| --- | --- | --- | --- | --- | --- | --- | --- |
| RSK-01 | A value is sent other than as typed: unit or prefix misread, rounding, or the computer's decimal separator. | Wrong pulse timing or level in the experiment. | 3 | 2 | 6 | Strict unit parsing, invalid text never sent (REQ-VAL-01); culture-independent wire format at the instrument's resolution (REQ-VAL-02); values round-trip (REQ-VAL-03); read back after writing (REQ-DLY-01); measured at each site (SITE OQ-02, OQ-03). | 2 |
| RSK-02 | The instrument rejects a setting but the screen shows the new value. | The user believes a setting is in force that is not. | 3 | 2 | 6 | Rejected values show the instrument's error and what it still holds (REQ-VAL-04); malformed replies reported (REQ-VAL-05). | 2 |
| RSK-03 | A reply is matched to the wrong query after a timeout. | Wrong values shown and saved. | 3 | 1 | 3 | Late replies discarded (REQ-CON-03). | 1 |
| RSK-04 | The connection drops or the instrument faults (PLL or rubidium unlock, lost external reference) unnoticed. | Experiment runs with no timing or wrong timebase. | 3 | 2 | 6 | Heartbeat every second with alerts (REQ-MON-01); fault and timebase alerts (REQ-MON-02); checked at each site (SITE OQ-06, OQ-07). | 2 |
| RSK-05 | A saved setup is applied to a different physical unit, or applied without the user knowing. | The wrong instrument is reconfigured. | 3 | 2 | 6 | Serial number checked on connect (REQ-SET-05); differences listed and nothing changed until the user chooses (REQ-SET-03); preview before restore or import (REQ-SET-04). | 2 |
| RSK-06 | A restore stops part-way. | The instrument is left half-configured. | 2 | 2 | 4 | Progress reported and the first rejected setting named (REQ-SET-02); undo (REQ-UI-02). | 2 |
| RSK-07 | Delays are linked in a loop or a channel to itself during a change. | Instrument error; delays not as intended. | 2 | 2 | 4 | Changes ordered so no loop forms (REQ-DLY-02); time from T0 shown (REQ-DLY-03). | 1 |
| RSK-08 | A change is made but not recorded in the audit trail. | Incomplete quality record. | 3 | 2 | 6 | Every change path recorded, including resets and terminal commands (REQ-AUD-01); outside changes reported (REQ-MON-03); checked at each site (SITE OQ-09). | 2 |
| RSK-09 | Audit records are altered or deleted outside Tempo. | Falsified quality record. | 3 | 2 | 6 | Signed, chained records and integrity check (REQ-AUD-03); private key readable only by its owner (REQ-AUD-05). Procedural: audit folder on a backed-up share with restricted write access; fingerprints compared at review (QUALITY-PLAN.md, records). | 3 |
| RSK-10 | Audit records are lost because the folder is unavailable. | Gap in the quality record. | 3 | 2 | 6 | Records held and written when the folder is back, with a red status bar warning (REQ-AUD-04). | 1 |
| RSK-11 | A configuration file is damaged or from a newer release. | Setups lost or misread. | 2 | 2 | 4 | Refused rather than misread; atomic saves (REQ-SET-06); unsaved setups offered on close (REQ-SET-07). | 1 |
| RSK-12 | Older firmware lacks a command. | Errors blamed on the wrong setting, or a false "lost connection". | 2 | 2 | 4 | Missing commands recognised and greyed out (REQ-FW-01). | 1 |
| RSK-13 | Single-shot external trigger state misread (armed or not). | A shot missed or fired unexpectedly. | 3 | 2 | 6 | Arm / Ready state tracked and cleared on change of source or disconnect (REQ-TRG-01); checked at each site (SITE OQ-08). | 2 |
| RSK-14 | An untested, altered or mislabelled build is installed. | Unverified software in use. | 3 | 2 | 6 | Releases only from `main` after every gate passes, with version tied to the commit and checksums (REQ-REL-01, REQ-REL-02); checksum checked at installation (SITE IQ-01). Open: programs are not code-signed (see QUALITY-PLAN.md, improvement actions). | 3 |
| RSK-15 | A third-party component has a known vulnerability or is replaced upstream. | Compromise of the computer or the program. | 3 | 1 | 3 | Dependency inventory and vulnerability gate on every build (REQ-SEC-02); versions pinned in the project files and changed only by reviewed pull requests. | 2 |
| RSK-16 | Another computer on the network reaches the local document server. | Information disclosure. | 2 | 1 | 2 | Answers only this computer and serves only the card (REQ-SEC-01). | 1 |
| RSK-17 | The simulated instrument differs from the real DG645, so tests pass that would fail on hardware. | Defects reach users. | 3 | 2 | 6 | Simulator enforces the instrument's limits and resolution (REQ-SIM-01); site OQ on real hardware (SITE OQ-02 to OQ-10); differences found are nonconformities that change the simulator (NONCONFORMITY.md). | 2 |
| RSK-18 | A release built on the Gitea mirror ships Windows programs whose user interface was not smoke-tested on Windows. | A Windows UI defect reaches users. | 2 | 1 | 2 | Same tests and Linux smoke test (REQ-UI-03); the release notes say so; sites prefer the GitHub release, which runs the Windows smoke test. | 1 |

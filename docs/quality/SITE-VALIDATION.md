# Tempo site validation protocol

| Document | QMS-TEMPO-06 |
| --- | --- |
| Owner | Maintainer (protocol); each site's quality lead (completed records) |
| Approval | Merging a reviewed pull request into `main` (protocol); the site's own sign-off (completed records) |
| Revision | The Git history of this file |

The automated tests show that Tempo sends the right commands to a simulated DG645. They cannot show that the pulses
that come out of *your* instrument are the ones you asked for, on *your* computer and network. ISO 9001:2015 clause
7.1.5.1 asks that resources used to monitor and measure are suitable for their purpose and kept fit for it, with
documented evidence; ISO/IEC 90003 applies this to the software that drives them, which is confirmed before first
use and after changes. This protocol is that confirmation and its record.

Carry it out:

* before Tempo is first used for work whose results matter;
* when a new release is installed: repeat IQ, then the OQ steps the release notes and the change touch (when in
  doubt, all of them);
* after a change to the instrument's firmware, the computer's operating system, or the network between them.

Keep the completed record (a printout of this page, or a copy of the record table at the end) with your quality
records. Do not run OQ on an instrument that is wired to an experiment: disconnect the outputs from anything they
drive, or use a second instrument.

You need: the DG645, an oscilloscope with a bandwidth of at least 500 MHz and its probes or 50 Ω cables, the
termination the DG645 operation manual specifies for its outputs, and the
[DG645 operation manual](../manuals/DG645m.pdf) for the instrument's specifications.

## Installation qualification (IQ)

| Step | Do | Acceptance | Verifies |
| --- | --- | --- | --- |
| IQ-01 | Download the program from the release page. Work out its SHA-256 checksum (Windows: `Get-FileHash Tempo.exe`; Linux: `sha256sum Tempo-linux-x64`) and compare it with `SHA256SUMS.txt` from the same release. | The checksums are identical. Record the version, the file name and the checksum. | REQ-REL-01 |
| IQ-02 | Install or copy the program. Open **Help ▸ About Tempo**. | The version shown is the version downloaded. Record the computer name and operating system. | REQ-REL-01 |
| IQ-03 | Open **View ▸ Audit trail**. Set the folder (**Change folder…**) to the backed-up location your site keeps quality records in, and press **Check integrity**. | The folder is the one chosen; the check passes. Record the folder and the signing key fingerprint shown. | REQ-AUD-03 |
| IQ-04 | Read the release's `Tempo-Verification-Record.md`. | It says *all requirements verified* and its version matches IQ-01. | REQ-REL-02 |

## Operational qualification (OQ)

Before OQ, put the instrument in a known state: on the **Setups** page, save its current settings to a memory
location or a setup file so they can be put back afterwards, then reset it.

| Step | Do | Acceptance | Verifies |
| --- | --- | --- | --- |
| OQ-01 | Add the instrument (name and address) and connect. | Tempo connects; the model and serial number shown match the instrument's rear panel label. | REQ-CON-02 |
| OQ-02 | Internal trigger at 1 kHz. Set A = T0 + 1 µs and B = A + 100 ns; connect T0 and AB to the oscilloscope; trigger on T0. Then set A = T0 + 10 ms. | The front panel shows the values typed. The AB pulse starts 1 µs (then 10 ms) after T0 and is 100 ns wide, within the delay accuracy in the operation manual. | REQ-VAL-02, REQ-DLY-01 |
| OQ-03 | On the **Outputs** page apply the TTL preset to AB, measure it, then the NIM preset, and measure again. | The levels on the oscilloscope match what Tempo shows for idle and pulse, within the output accuracy in the operation manual, with the specified termination. | REQ-OUT-01 |
| OQ-04 | Type a delay of `2001 s` for channel C, then a value of `abc`. | Both are refused with a reason; the front panel still shows the previous value of C. | REQ-VAL-04 |
| OQ-05 | Save the setup (Ctrl+S). Change two delays on the front panel by hand. Disconnect and connect again. Choose to load the saved setup. | Tempo lists the two differences with both values; after loading, the front panel matches the saved setup. | REQ-SET-02, REQ-SET-03 |
| OQ-06 | With the instrument connected, unplug its network cable; after the alert, plug it back in. | An alert shows within a few seconds of unplugging; it clears after reconnecting. | REQ-MON-01 |
| OQ-07 | Only if your site uses an external 10 MHz reference: with it locked, remove the reference. | An alert reports the change of timebase. | REQ-MON-02 |
| OQ-08 | Set the trigger to single-shot external, rising edge. Press **Arm**, then apply one edge to the trigger input. | The button and status bar show **Ready** after arming; one shot is seen on the oscilloscope; Ready clears. | REQ-TRG-01 |
| OQ-09 | Open the audit trail. Check that the changes from OQ-02 to OQ-05 are there with your user name, the instrument's serial number and old and new values. Download the records. Copy the month's CSV file to a separate test folder, change one value in the copy with a text editor, point the audit trail at the test folder and press **Check integrity**; then point it back at the real folder. | Every change is recorded. The check of the altered copy reports the altered record; the check of the real folder passes. Never edit the real files. | REQ-AUD-01, REQ-AUD-03 |
| OQ-10 | Change a delay on the instrument's front panel while Tempo is connected. | Tempo reports that the instrument was changed outside Tempo. | REQ-MON-03 |

Afterwards, put back the settings you saved before OQ.

## Performance qualification (PQ)

| Step | Do | Acceptance | Verifies |
| --- | --- | --- | --- |
| PQ-01 | Run your own procedure for the experiment Tempo will be used for, with Tempo controlling the instrument, and check the result by the method your procedure uses. | Your procedure's acceptance criteria are met. | Site-specific |

## Record

| Item | Entry |
| --- | --- |
| Site and instrument (model, serial number, firmware) | |
| Computer and operating system | |
| Tempo version and SHA-256 checksum | |
| Oscilloscope (model, serial number, calibration due date) | |
| Reason for validation (first use / new release / other change) | |

| Step | Pass / fail / not applicable | Observed result or deviation | Initials | Date |
| --- | --- | --- | --- | --- |
| IQ-01 | | | | |
| IQ-02 | | | | |
| IQ-03 | | | | |
| IQ-04 | | | | |
| OQ-01 | | | | |
| OQ-02 | | | | |
| OQ-03 | | | | |
| OQ-04 | | | | |
| OQ-05 | | | | |
| OQ-06 | | | | |
| OQ-07 | | | | |
| OQ-08 | | | | |
| OQ-09 | | | | |
| OQ-10 | | | | |
| PQ-01 | | | | |

A failed step is a nonconformity: do not use the release for work until it is resolved, and report it as described
in [NONCONFORMITY.md](NONCONFORMITY.md).

| Conclusion | Validated for use / not validated |
| --- | --- |
| Performed by (name, signature, date) | |
| Approved by (name, signature, date) | |

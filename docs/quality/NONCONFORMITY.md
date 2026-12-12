# Nonconformity and corrective action

| Document | QMS-TEMPO-05 |
| --- | --- |
| Owner | Maintainer |
| Approval | Merging a reviewed pull request into `main` |
| Revision | The Git history of this file |

This is how a defect in Tempo, a failed validation step, or a complaint is handled, so that ISO 9001:2015 clauses
8.7 (control of nonconforming outputs) and 10.2 (nonconformity and corrective action) are met. The record of each
nonconformity is its GitHub issue: the form, the comments, the linked pull request and the release that fixed it.
Issues are never deleted; a duplicate or invalid report is closed with the reason.

## 1. Report

Anyone who finds that Tempo does not do what [REQUIREMENTS.md](REQUIREMENTS.md), the user guide or the release
notes say opens an issue with the **Nonconformity or bug** form. The form asks for the version (Help ▸ About Tempo),
the operating system, the instrument's firmware, what was expected, what happened, and whether a wrong timing or
level reached the instrument or an audit record is affected.

## 2. Classify (within two working days)

The maintainer sets one severity label:

| Severity | Meaning | Containment |
| --- | --- | --- |
| **Critical** | A wrong timing or level can reach the instrument without the user knowing, an audit record can be lost or altered undetected, or a *Critical* requirement is not met. | Within one working day: mark the affected releases as pre-release (they stop being *Latest*), add a warning to their release notes naming the issue, and tell the sites that use them. |
| **Major** | A requirement is not met but the user can see it (an error is shown, a value is refused that should be accepted), or work must be repeated. | Add a known-issue note to the latest release's notes. |
| **Minor** | Wording, appearance or inconvenience; no requirement affected. | None. |

A failed site validation step is at least Major until classified. If the report shows the risk register is wrong
(a hazard not listed, or a likelihood too low), that is recorded on the issue and the register is updated in the fix.

## 3. Correct and find the cause

1. **Correction.** Fix the defect on a branch, in a pull request that links the issue (`Fixes #nn`).
2. **Root cause.** Record on the issue why it happened (for example *5 whys*): the requirement was missing or
   unclear, the simulator differed from the instrument, a test did not cover the case, or a review missed it.
3. **Corrective action.** Remove the cause, not only the symptom:
   * add a test that fails without the fix and passes with it, and name it in [REQUIREMENTS.md](REQUIREMENTS.md)
     against the requirement concerned (a new requirement if none covered it);
   * if the simulator differed from the instrument, change the simulator to match and add a `SimulatorTests` test;
   * update the [risk register](RISK-REGISTER.md) if a Critical or Major issue showed a new hazard or a wrong rating;
   * consider whether the same cause can affect other features, and check them.

## 4. Verify and close

The release that contains the pull request is the corrected output. Its verification record shows the new test
passing. For Critical and Major issues the maintainer checks the fix in the released program (and, for a failed site
step, the site repeats that step) before closing the issue, and notes the release number. A Critical issue's
warning stays on the affected releases.

## 5. Review

At the management review (see [QUALITY-PLAN.md](QUALITY-PLAN.md#monitoring-review-and-improvement)) the open and
closed nonconformities of the period are reviewed for trends, such as several caused by the same gap.

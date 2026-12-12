# Tempo quality documentation

| Document | QMS-TEMPO-01 |
| --- | --- |
| Owner | Maintainer |
| Approval | Merging a reviewed pull request into `main` |
| Revision | The Git history of this file |

These documents describe how Tempo is controlled as software, so that an organisation with an **ISO 9001:2015**
quality management system can use it and show an auditor the evidence. They follow **ISO/IEC/IEEE 90003:2018**,
which explains how ISO 9001 applies to software.

ISO 9001 certification belongs to an organisation's quality management system, not to a program. What Tempo can do
is supply, for its own life cycle, the documented information and records that system needs, and features (such as
the signed audit trail) that help the user's own records. The map below says, clause by clause, which part Tempo
covers and which stays with the organisation using it.

| Document | What it is |
| --- | --- |
| [QUALITY-PLAN.md](QUALITY-PLAN.md) | How Tempo is developed, verified, released and maintained: roles, life cycle, document control, records, release criteria, suppliers, review. |
| [REQUIREMENTS.md](REQUIREMENTS.md) | What Tempo must do, each requirement with the tests that verify it. Checked on every build. |
| [RISK-REGISTER.md](RISK-REGISTER.md) | What could go wrong in use, its controls and the risk left. |
| [NONCONFORMITY.md](NONCONFORMITY.md) | How defects and complaints are reported, contained, corrected and closed. |
| [SITE-VALIDATION.md](SITE-VALIDATION.md) | The installation and operational qualification each site carries out on its own instrument, with a record form. |

Each release also carries `Tempo-Verification-Record.md` (every requirement with the result of its tests in that
build), `Tempo-Test-Results.zip` (the test results and code coverage) and `Tempo-Dependencies.md` (every
third-party package and its known vulnerabilities).

## ISO 9001 clause map

*Tempo* means the clause is met for Tempo's software life cycle by the evidence named. *Site* means the organisation
using Tempo meets it in its own system; Tempo may help.

| Clause | Requirement | Covered by | Evidence |
| --- | --- | --- | --- |
| 4.1–4.4 | Context, interested parties, scope, QMS processes | Site; Tempo for its life cycle | [QUALITY-PLAN.md](QUALITY-PLAN.md) scope and life cycle |
| 5.1–5.3 | Leadership, quality policy, roles | Site; Tempo for its roles | QUALITY-PLAN.md roles; `.github/CODEOWNERS` |
| 6.1 | Actions to address risks and opportunities | Tempo | [RISK-REGISTER.md](RISK-REGISTER.md), with controls traced to tested requirements |
| 6.2 | Quality objectives | Site | Release gates in QUALITY-PLAN.md can serve as software objectives |
| 6.3 | Planning of changes | Tempo | Life cycle and pull request checklist |
| 7.1.5 | Monitoring and measuring resources | Site, with Tempo's help | [SITE-VALIDATION.md](SITE-VALIDATION.md); the DG645's own calibration is the site's |
| 7.2–7.4 | Competence, awareness, communication | Site | [User guide](../USER-GUIDE.md), quick reference card, built-in help |
| 7.5 | Documented information: creation, control, retention | Tempo | QUALITY-PLAN.md document control and records; Git history; releases |
| 7.5.3 | Protection and integrity of records | Tempo (feature) and Site | Signed, chained audit trail (REQ-AUD-01 to 06); site chooses a backed-up folder |
| 8.1 | Operational planning and control | Tempo | QUALITY-PLAN.md |
| 8.2 | Requirements for products | Tempo | [REQUIREMENTS.md](REQUIREMENTS.md) |
| 8.3.2 | Design and development planning | Tempo | QUALITY-PLAN.md life cycle |
| 8.3.3 | Design inputs, including consequences of failure | Tempo | REQUIREMENTS.md; RISK-REGISTER.md |
| 8.3.4 | Design controls: reviews, verification, validation | Tempo and Site | Pull request reviews; automated tests and smoke tests; `Tempo-Verification-Record.md`; site validation |
| 8.3.5 | Design outputs | Tempo | Source, `Tempo-Reference.md`, user guide, released programs |
| 8.3.6 | Design changes | Tempo | Issues, pull requests and their checklist, Git history |
| 8.4 | Externally provided products and services | Tempo | QUALITY-PLAN.md external providers; `Tempo-Dependencies.md`; dependency gate |
| 8.5.1 | Controlled conditions of production | Tempo | Reproducible builds in CI from a pinned SDK (`global.json`) and pinned packages |
| 8.5.2 | Identification and traceability | Tempo | Version 1.0.N tied to a commit and tag; `SHA256SUMS.txt`; software version in every audit record |
| 8.5.3 | Property of customers | Site | Configurations, setups and audit records stay on the site's computers; Tempo sends nothing elsewhere |
| 8.5.5 | Post-delivery activities | Tempo | Releases, known-issue notes, nonconformity process |
| 8.5.6 | Control of changes | Tempo | Pull request approval; protected `main` |
| 8.6 | Release of products | Tempo | Release gates enforced by the workflow; verification record |
| 8.7 | Control of nonconforming outputs | Tempo | [NONCONFORMITY.md](NONCONFORMITY.md): containment by withdrawing affected releases |
| 9.1 | Monitoring, measurement, analysis | Tempo for the software | Test and coverage results per release; management review issue |
| 9.2 | Internal audit | Site | These documents are the audit criteria for Tempo |
| 9.3 | Management review | Site; Tempo for the software | QUALITY-PLAN.md review |
| 10.2 | Nonconformity and corrective action | Tempo | NONCONFORMITY.md; issues with root cause and regression test |
| 10.3 | Continual improvement | Tempo | Improvement actions in QUALITY-PLAN.md |

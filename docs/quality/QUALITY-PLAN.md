# Tempo software quality plan

| Document | QMS-TEMPO-02 |
| --- | --- |
| Owner | Maintainer |
| Approval | Merging a reviewed pull request into `main` |
| Revision | The Git history of this file |
| Applies to | Tempo, the DG645 controller in this repository, from the release that first contains this file |

## Purpose and scope

This plan describes how Tempo is specified, developed, verified, released and maintained, so that an organisation
whose quality management system is certified to **ISO 9001:2015** can use Tempo as a controlled piece of software
and show an auditor how it is controlled. It follows **ISO/IEC/IEEE 90003:2018**, the guidance for applying ISO 9001
to software.

ISO 9001 certifies an organisation's quality management system, not a product: no software is "ISO 9001 certified"
on its own. This plan covers the software life cycle (clauses 7.5 and 8 as they apply to Tempo). The organisation
using Tempo keeps the parts that are its own, such as its quality policy, objectives, competence records and
management review; see [the clause map](README.md#iso-9001-clause-map).

## Roles

| Role | Responsibility |
| --- | --- |
| **Maintainer** | Owns this plan, the requirements and the risk register; reviews and merges pull requests; classifies nonconformities; is the release authority. Named in `.github/CODEOWNERS`. |
| **Contributor** | Proposes changes by pull request, following the pull request checklist. |
| **Reviewer** | Reviews a pull request against its checklist. Where there is a second person, the reviewer is not the author. When the maintainer is the only person, the automated gates are the independent check and the maintainer completes the checklist; this is recorded in the pull request. |
| **Site quality lead** (user organisation) | Decides whether to adopt a release, carries out the [site validation](SITE-VALIDATION.md), keeps the audit trail folder and the validation records, reports nonconformities. |

## Life cycle

Every change, however small, follows the same path (clauses 8.3.2 to 8.3.6 and 8.5.6):

1. **Request.** A change request or nonconformity is opened as a GitHub issue using its form. It says what is
   needed and why.
2. **Requirements.** If the change adds or alters behaviour, [REQUIREMENTS.md](REQUIREMENTS.md) is updated in the
   same pull request (design input, clause 8.3.3), and the [risk register](RISK-REGISTER.md) is reviewed when a
   *Critical* requirement is touched.
3. **Design and build.** Work is done on a branch. The design is the code itself, its comments, and the generated
   reference (`Tempo-Reference.md`) attached to each release (design output, clause 8.3.5).
4. **Verification.** The pull request build runs on Windows and Linux: compile, every automated test with code
   coverage, the UI smoke test of the published program in both themes, the generated reference, the traceability
   check and the dependency check. All must pass. A change in behaviour comes with tests that are named in
   REQUIREMENTS.md.
5. **Review and approval.** The pull request is reviewed against its checklist and merged into `main`. The merge is
   the approval (clause 8.3.4 b, 8.5.6). `main` is protected (see [Repository settings](#repository-settings)).
6. **Release.** Every merge to `main` is released automatically, but only after every gate has passed again on the
   merged commit (clause 8.6). See [Release](#release).
7. **Validation.** Each site validates the release for its use before relying on it ([SITE-VALIDATION.md](SITE-VALIDATION.md),
   clause 8.3.4 d).
8. **Feedback.** Problems come back as nonconformities ([NONCONFORMITY.md](NONCONFORMITY.md)).

## Document control

The documented information of this plan (clause 7.5) is the files in `docs/quality/`, `docs/USER-GUIDE.md`,
`README.md` and the `.github` templates.

* **Identification.** Each quality document carries a document number (QMS-TEMPO-nn) and owner in its header.
* **Approval and issue.** A document is approved by merging a reviewed pull request that changes it. The issued
  revision is the copy in the release built from that merge (tag `v1.0.N`).
* **Changes.** The Git history shows who changed what and when; the pull request shows why and who approved it.
* **Obsolete documents.** Superseded revisions remain in the Git history and earlier release tags; only the copy on
  `main` is current.
* **External documents.** The DG645 manuals in `docs/manuals` are external documents, fetched from Stanford Research
  Systems by the *Fetch DG645 manuals* workflow, and are not edited.

| Number | Document |
| --- | --- |
| QMS-TEMPO-01 | [Quality documentation index and clause map](README.md) |
| QMS-TEMPO-02 | This quality plan |
| QMS-TEMPO-03 | [Requirements and traceability](REQUIREMENTS.md) |
| QMS-TEMPO-04 | [Risk register](RISK-REGISTER.md) |
| QMS-TEMPO-05 | [Nonconformity and corrective action](NONCONFORMITY.md) |
| QMS-TEMPO-06 | [Site validation protocol](SITE-VALIDATION.md) |
| — | [User guide](../USER-GUIDE.md), [README](../../README.md), the pull request and issue templates in `.github` |

## Records

Records (retained documented information, clause 7.5.3) and how long they are kept:

| Record | Where | Kept |
| --- | --- | --- |
| Requirements, design and code history | Git history of `main`, on GitHub and on the Gitea mirror | Indefinitely |
| Change requests, nonconformities, root causes and corrective actions | GitHub issues | Indefinitely; never deleted |
| Review and approval of each change | GitHub pull requests | Indefinitely |
| Verification of each release | Release files `Tempo-Verification-Record.md`, `Tempo-Test-Results.zip` (test results and code coverage) and `Tempo-Dependencies.md` | As long as the release exists. Releases are not deleted; one withdrawn for a Critical nonconformity is marked pre-release and keeps its files. |
| Released programs and their checksums | Release files and `SHA256SUMS.txt`, on GitHub and Gitea | As above |
| Build logs and smoke test screenshots | GitHub Actions | 90 days by default (logs) and 7 days (screenshots); the release files above are the retained evidence |
| Changes made with Tempo | The audit trail folder chosen at each site | Set by the site's retention policy. The folder should be a backed-up share with write access limited to Tempo's users; check integrity and compare key fingerprints at each periodic review. |
| Site validation records | The site's quality records | Set by the site's retention policy |

## Identification and traceability

(Clause 8.5.2.) Each release is version `1.0.N`, where N is the number of commits on `main`, tagged `v1.0.N` on the
commit it was built from. GitHub and the Gitea mirror give a commit the same number. The version is shown in
**Help ▸ About Tempo** and written into the *Software* column of every audit trail record, so every recorded change
can be traced to the exact source that made it. `SHA256SUMS.txt` identifies each released file.

## Release

(Clauses 8.5.1 and 8.6.) A release is published only when, for the merged commit:

* the solution builds on Windows and Linux;
* every automated test passes on both;
* the UI smoke test passes for the standard and portable programs on both;
* the reference generates;
* the traceability check passes, and every test named in REQUIREMENTS.md ran and passed on both platforms
  (the verification record says *all requirements verified*);
* the dependency check finds no known vulnerability of high or critical severity.

The release workflow enforces this: the release job depends on every other job. The release carries the
verification record, the test results with coverage, and the dependency inventory, so the evidence for a release is
kept with it.

Releases built by the Gitea mirror pass the same gates except the Windows UI smoke test, which needs a Windows
runner; their notes say so. Prefer the GitHub release where Windows is used.

## External providers

(Clause 8.4.) Tempo uses third-party components: the .NET SDK and runtime (version fixed in `global.json`),
NuGet packages (versions fixed in the `.csproj` files), GitHub Actions and their runners, and the Python packages of
the reference generator (`tools/reference/requirements.txt`).

* A component is added or its version changed only by a reviewed pull request; the reason is given there.
* Every build lists every package, direct and transitive, and fails on a known vulnerability of high or critical
  severity (`tools/quality/check_dependencies.py`). The list is attached to each release as `Tempo-Dependencies.md`.
* A moderate or low vulnerability is shown in that list and handled as a Minor nonconformity.

## Repository settings

These controls live in the repository's settings rather than its files. The maintainer keeps them set:

* **Branch protection on `main`**: require a pull request before merging; require the status checks *Windows*,
  *Linux*, *Reference* and *Quality* to pass; do not allow force pushes or deletion.
* **Issue labels**: `nonconformity`, `change request`, `severity: critical`, `severity: major`, `severity: minor`.
* **Releases** are never deleted (see Records).

## Monitoring, review and improvement

(Clauses 9.1, 9.3 and 10.3.) At least once a year, and after any Critical nonconformity, the maintainer reviews and
records the result as a GitHub issue labelled `management review`:

* nonconformities opened and closed, by severity and root cause, and how long they took;
* the trend in automated tests and code coverage (from the releases' verification records);
* dependency findings;
* site feedback and validation failures;
* whether the risk register and this plan are still right;
* actions, each with an owner, as change requests.

Improvement actions open when this plan was written:

| Action | Why |
| --- | --- |
| Code-sign the Windows programs. | Lets users confirm the publisher as well as the checksum (RSK-14). |
| Add a second reviewer when one is available. | Independent review of changes (Roles). |

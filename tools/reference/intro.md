# Tempo complete reference

Every part of Tempo, listed item by item: each window, page, menu, button, field and keyboard shortcut; every instrument setting and the DG645 command behind it; and every class, method, property, field and event in the source code, with tags, cross-references and descriptions. The [user guide](USER-GUIDE.md) explains how to *use* Tempo. This reference says *what is there and how it fits together*.

> **This file is generated** from the source by `tools/reference/generate.py`, and every release attaches a fresh copy as `Tempo-Reference.md`, so it always matches that release. The descriptions come from the code's own documentation comments, tooltips and help text, so improving those improves this file; the overview sections come from `tools/reference/intro.md`. To make one yourself: `pip install -r tools/reference/requirements.txt`, then `python3 tools/reference/generate.py`.

{{STATS}}

## Contents

1. [How to read this reference](#how-to-read-this-reference): item IDs and tags
2. [Architecture](#architecture): the projects and how a change reaches the instrument
3. [Screen map](#screen-map): where everything is on screen
4. [User interface, item by item](#part-ui): every window and page
5. [Keyboard shortcuts](#part-shortcuts)
6. [Instrument settings](#part-settings): every setting on every page, with its limits and DG645 command
7. [Actions](#part-actions): every button and menu command, what runs it and when it is unavailable
8. [DG645 commands](#part-dg645): every remote command, which code sends it and which fields use it
9. [Code reference](#part-code): every type and member, by project and namespace
10. [Tests](#part-tests): every automated test
11. [Theme resources](#part-resources): colours, brushes, glyphs and styles
12. [Tag index](#tag-index)

## How to read this reference

**Item IDs.** Every user-interface item has an ID such as `UI.TriggerView.002`: the file it is defined in, then its position in that file. Every type and member has a link target, so other entries can point to it. IDs change when items are added or moved, so quote them alongside the item's name.

**Source links** such as [Dg645Client.cs:405](../src/StanfordController.Core/Dg645Client.cs#L405) open the line that defines the item.

**Descriptions** come from the code's documentation comments, tooltips and help text, from the interface or base member a member implements, or from `tools/reference/descriptions.py`. Where the code says nothing at all, the description is worked out from the code itself and shown *in italics*: the value of a one-line property (*Value: `_profile.Name`*), what a one-line method returns, how an enum value is shown on screen, or the member's name in words.

**Tags** appear in grey after each entry, so you can search this file for every item of one kind:

| Tag | Meaning |
| --- | --- |
| `#core`, `#presentation`, `#app`, `#tests` | The project the item is in (see [Architecture](#architecture)) |
| `#area:audit`, `#area:protocol`, … | The folder or namespace within the project, such as the audit trail or the DG645 protocol |
| `#class`, `#record`, `#struct`, `#interface`, `#enum`, `#delegate` | Kinds of type |
| `#method`, `#constructor`, `#property`, `#field`, `#const`, `#event`, `#enum-value`, `#indexer`, `#operator` | Kinds of member |
| `#public`, `#internal`, `#protected`, `#private` | Who can use it |
| `#static`, `#async`, `#abstract`, `#virtual`, `#override`, `#readonly`, `#sealed`, `#partial` | Modifiers |
| `#setting` | A view-model property that shows and changes one instrument setting ([Instrument settings](#part-settings)) |
| `#command` | A view-model property behind a button, menu item or shortcut ([Actions](#part-actions)) |
| `#ui-bound` | Shown or used by at least one item on screen |
| `#dg645:TSRC` | Sends or handles that DG645 remote command ([DG645 commands](#part-dg645)) |
| `#ui:button`, `#ui:menu`, `#ui:field`, `#ui:display`, … | Kinds of on-screen item |
| `#shortcut` | Has a keyboard shortcut |
| `#test`, `#theory` | An automated test; a theory runs once per set of example values |

## Architecture

Tempo is a .NET 10 desktop program built with [Avalonia](https://avaloniaui.net/). The source is split into three projects, plus one for the tests, and each depends only on those before it:

| Project | Folder | What it holds | Depends on |
| --- | --- | --- | --- |
| **Core** `#core` | `src/StanfordController.Core` | Everything that talks to a DG645, with no user interface: the typed [client](#t-core-dg645client), the [protocol](#part-dg645) names and formats, the TCP and simulated [transports](#t-core-idg645transport), the [simulated instrument](#t-core-dg645simulator), complete [setups](#t-core-dg645settings), saved [instruments](#t-core-instrumentprofile) and configuration files, [network discovery](#t-core-lanscanner), engineering [units](#t-core-engineeringunits), and the signed [audit trail](#t-core-audittrailstore). | — |
| **Presentation** `#presentation` | `src/StanfordController.Presentation` | The view models: what each window and page shows and does, independent of how it is drawn. Every instrument setting is a [parameter view model](#t-presentation-parameterviewmodel); every button is a [command](#t-presentation-asyncrelaycommand). Also the user guide's Markdown reader, preferences, file locations and the audit log service. | Core |
| **App** `#app` | `src/StanfordController.App` | The Avalonia program: windows, pages and dialogs (`.axaml`), their code-behind, the timing diagram control, themes, behaviours, the dialog service, and the UI smoke test run in CI. | Core, Presentation |
| **Tests** `#tests` | `tests/StanfordController.Tests` | xUnit tests of Core and Presentation, run against the simulated instrument and a fake TCP server. | Core, Presentation |

```mermaid
flowchart LR
    subgraph App["App (Avalonia)"]
        V["Windows, pages, dialogs<br/>(.axaml)"]
    end
    subgraph Presentation
        VM["View models<br/>MainViewModel, InstrumentSessionViewModel,<br/>page view models, parameters, commands"]
        S["Services<br/>AuditLog, AppSettings, AppPaths"]
    end
    subgraph Core
        C["Dg645Client"]
        T["Transports<br/>TcpTransport, SimulatorTransport"]
        A["AuditTrailStore<br/>+ AuditSigningKey"]
        P["Profiles, setups,<br/>units, discovery"]
    end
    D[("DG645<br/>TCP port 5025")]
    Sim[("Dg645Simulator")]
    V -- "bindings" --> VM
    VM --> C
    VM --> S
    S --> A
    VM --> P
    C --> T
    T --> D
    T --> Sim
```

### How a change reaches the instrument

When you type a value into a field, for example **Internal rate** on the Trigger page ([UI.TriggerView.002](#ui-triggerview-002)):

1. The field is a [text parameter](#t-presentation-editableparameterviewmodel) bound to [`TriggerViewModel.Rate`](#m-triggerviewmodel-rate). Pressing Enter runs its commit command.
2. The text is parsed with [`EngineeringUnits`](#t-core-engineeringunits) (`2.5 kHz` → 2500) and checked against the setting's limits. Text that does not parse or is out of range is not sent, and the field explains why.
3. The view model calls [`Dg645Client.SetTriggerRateAsync`](#m-dg645client-settriggerrateasync), which sends `TRAT 2500` through the [transport](#t-core-idg645transport) and then asks for the instrument's error queue (`LERR?`). If the instrument rejected the value, the field shows the reason, such as *Illegal value (error 10)*.
4. The value is read back (`TRAT?`), so the field always shows what the instrument really holds.
5. The change is [recorded in the audit trail](#t-presentation-auditlog) with the old and new values, then [signed](#t-core-auditsigningkey) and appended to this month's CSV file. An [undo step](#t-presentation-undostep) is added, and the other pages are told the setup has changed.

```mermaid
sequenceDiagram
    participant UI as Field (UI.TriggerView.002)
    participant P as EditableParameterViewModel
    participant C as Dg645Client
    participant D as DG645
    participant A as AuditLog / AuditTrailStore
    UI->>P: Enter: "2.5 kHz"
    P->>P: parse and check limits
    P->>C: SetTriggerRateAsync(2500)
    C->>D: TRAT 2500
    C->>D: LERR?
    D-->>C: 0
    P->>C: GetTriggerRateAsync()
    C->>D: TRAT?
    D-->>C: +2500.000000
    P->>A: Changed "Internal rate" 10 kHz → 2.5 kHz
    A->>A: sign and append record
```

If the instrument's firmware does not have a command, the client marks it unsupported and never sends it again, and every field that needs it is greyed out with the text *Not available* ([`ParameterViewModel.IsUnsupported`](#m-parameterviewmodel-isunsupported)).

## Screen map

```text
┌ Main window (UI.MainWindow) ────────────────────────────────────────────────────────────────┐
│ Menu bar: File · Edit · Instrument · View · Help                                             │
│ Alert bars (lost connection, faults)                                                         │
├ Instrument list ──────┬ Instrument page (UI.InstrumentPage) ─────────────────────────────────┤
│ Add… · Find…          │ Header: name, address, model · Reason for changes · connection state │
│ Saved instruments     │ Command bar: Connect · Edit · Refresh · Trigger · Undo · Redo · …    │
│ (double-click to      │ Session (UI.SessionView): page tabs                                  │
│  connect, right-click │  Delays · Outputs · Trigger · Burst · Scan · Setups · Status ·       │
│  for more)            │  Interfaces · Terminal · All channels                                │
│                       │ Communication log (Ctrl+L)                                           │
├───────────────────────┴──────────────────────────────────────────────────────────────────────┤
│ Status bar: state · trigger · burst · Setup not saved · message · configuration · Portable   │
└──────────────────────────────────────────────────────────────────────────────────────────────┘
```

| Area | Defined in | View model |
| --- | --- | --- |
| Main window: menus, alerts, instrument list, status bar | [Main window](#ui-mainwindow) | [`MainViewModel`](#t-presentation-mainviewmodel) |
| Instrument page: header and command bar | [Instrument page](#ui-instrumentpage) | [`InstrumentItemViewModel`](#t-presentation-instrumentitemviewmodel) |
| Page tabs and communication log | [Instrument session](#ui-sessionview) | [`InstrumentSessionViewModel`](#t-presentation-instrumentsessionviewmodel) |
| Delays page | [Delays](#ui-delaysview) | [`ChannelDelayViewModel`](#t-presentation-channeldelayviewmodel), [`PulseViewModel`](#t-presentation-pulseviewmodel) |
| Outputs page | [Outputs](#ui-outputsview) | [`OutputViewModel`](#t-presentation-outputviewmodel) |
| Trigger page | [Trigger](#ui-triggerview) | [`TriggerViewModel`](#t-presentation-triggerviewmodel) |
| Burst page | [Burst](#ui-burstview) | [`BurstViewModel`](#t-presentation-burstviewmodel) |
| Scan page | [Scan](#ui-scanview) | [`DelayScanViewModel`](#t-presentation-delayscanviewmodel) |
| Setups page | [Setups](#ui-setupsview) | [`InstrumentSessionViewModel`](#t-presentation-instrumentsessionviewmodel) |
| Status page | [Status](#ui-statusview) | [`StatusViewModel`](#t-presentation-statusviewmodel) |
| Interfaces page | [Interfaces](#ui-interfacesview) | [`InterfaceViewModel`](#t-presentation-interfaceviewmodel) |
| Terminal page | [Terminal](#ui-terminalview) | [`TerminalViewModel`](#t-presentation-terminalviewmodel) |
| All channels page | [All channels](#ui-channeloverviewview) | [`ChannelOverviewViewModel`](#t-presentation-channeloverviewviewmodel) |
| Add or edit an instrument | [Instrument editor](#ui-profileeditorwindow) | [`ProfileEditorViewModel`](#t-presentation-profileeditorviewmodel) |
| Find instruments on the network | [Find instruments](#ui-discoverywindow) | [`DiscoveryViewModel`](#t-presentation-discoveryviewmodel) |
| Audit trail | [Audit trail window](#ui-audittrailwindow) | [`AuditTrailViewModel`](#t-presentation-audittrailviewmodel) |
| User guide | [Help window](#ui-helpwindow) | [`HelpViewModel`](#t-presentation-helpviewmodel) |
| About, messages and questions | [About](#ui-aboutwindow), [Message dialog](#ui-messagedialog) | code-behind |
| How settings are drawn wherever they appear | [App templates](#ui-app) | [`ParameterViewModel`](#t-presentation-parameterviewmodel) |

### Files Tempo keeps

| File | Where | Written by |
| --- | --- | --- |
| Configurations (`*.tempo`): saved instruments and their setups | `Default.tempo` in the data folder, others wherever you save them | [`ConfigurationStore`](#t-core-configurationstore) |
| Preferences (`settings.json`) | The data folder | [`AppSettingsStore`](#t-presentation-appsettingsstore) |
| Exported setups (`*.dg645.json`) | Wherever you save them | [`Dg645Settings`](#t-core-dg645settings) |
| Audit trail (`Tempo audit trail YYYY-MM COMPUTER.csv`) | `Audit trail` in the data folder, or a folder you choose | [`AuditTrailStore`](#t-core-audittrailstore) |
| Audit signing key (`audit-signing.key`) | The data folder | [`AuditSigningKey`](#t-core-auditsigningkey) |

The data folder is `%APPDATA%\Tempo` on Windows, `~/.config/Tempo` on Linux, and `Tempo-data` beside the portable program ([`AppPaths`](#t-presentation-apppaths)).

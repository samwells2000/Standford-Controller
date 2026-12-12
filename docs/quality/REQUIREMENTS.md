# Tempo software requirements and traceability

| Document | QMS-TEMPO-03 |
| --- | --- |
| Owner | Maintainer |
| Approval | Merging a reviewed pull request into `main` (see [QUALITY-PLAN.md](QUALITY-PLAN.md#document-control)) |
| Revision | The Git history of this file; the release built from that commit is the issue |

This is the list of what Tempo must do (ISO 9001:2015 clause 8.2.2 and the design inputs of clause 8.3.3), and of
what shows that it does it (clause 8.3.4). Each requirement has an ID that does not change and is never reused. A
requirement that is withdrawn stays in the table, marked *Withdrawn*, with the release that removed it.

The **Verified by** column is checked on every build by `tools/quality/check_traceability.py`, so a test that is
renamed or removed without updating this file stops the build. Every release then attaches
`Tempo-Verification-Record.md`: this table again, with the result of each test in that build.

* `ClassName.MethodName` is an automated test in `tests/StanfordController.Tests`. The tests run against the
  simulated DG645 (`Dg645Simulator`), which reproduces the instrument's limits, resolution and error codes, and
  against a real TCP socket.
* `CI:Step name` is a step of the release build that must pass before a release is published.
* `SITE:OQ-nn` is a step of the [site validation protocol](SITE-VALIDATION.md), done by each site on its own
  instrument, for what the simulator cannot show: the pulses that actually come out of the DG645.

Requirements are grouped by area. *Critical* marks a requirement whose failure could put a wrong timing or level on
the instrument without the user knowing, or lose an audit record; these are the controls named in the
[risk register](RISK-REGISTER.md).

## Instruments and connection (CON)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-CON-01 | Instruments are saved under a unique name with a host, port and timeout; a name already in use, a malformed host, or a port or timeout out of range is refused with the reason. | `ConfigurationStoreTests.ValidationRequiresAUniqueNameAndAValidHost` `SettingsAndProfilesTests.NamesMustDifferIgnoringCaseAndSpaces` `SettingsAndProfilesTests.PortsAndTimeoutsMustBeInRange` `ImprovementTests.HostValidationCatchesMalformedAddresses` |
| REQ-CON-02 | Connecting over TCP/IP reads the instrument's identity, including its serial number, and clears errors left in its queue from before. | `ClientTests.ConnectingReadsTheIdentityAndClearsOldErrors` `ConfigurationOpeningTests.SerialNumberIsReadFromTheIdentity` `TcpTransportTests.ClientWorksOverARealSocketWithFragmentedReplies` `SITE:OQ-01` |
| REQ-CON-03 | *Critical.* Nothing is sent before a connection is made, and a reply that arrives late is discarded rather than taken as the answer to the next query. | `ClientTests.NothingIsSentBeforeConnecting` `TcpTransportTests.LateReplyIsDiscardedInsteadOfAnsweringTheNextQuery` |
| REQ-CON-04 | An address can be tested before it is saved, and the test says what is wrong without connecting. | `HelpEditorAndPathsTests.TestingABadAddressSaysWhatIsWrongWithoutConnecting` `HelpEditorAndPathsTests.TestingAnAddressWhereNothingListensSaysSo` `HelpEditorAndPathsTests.TestingAnInstrumentThatAnswersShowsItsIdentity` `ViewModelTests.ProfileEditorTestsTheConnection` |
| REQ-CON-05 | Instruments can be found on the local network, each listed once, and a scan can be cancelled. | `UnitsAndDiscoveryTests.AScanFindsTheInstrumentAndListsEachAddressOnce` `UnitsAndDiscoveryTests.ACancelledScanStops` `TcpTransportTests.ScannerProbeReadsTheIdentity` `TcpTransportTests.SubnetEnumerationSkipsNetworkBroadcastAndSelf` |
| REQ-CON-06 | Disconnecting returns the front panel to local control unless asked not to. | `ClientTests.DisconnectingReturnsTheFrontPanelUnlessAskedNotTo` |

## Values and units (VAL)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-VAL-01 | *Critical.* Times, frequencies and voltages are accepted with units and SI prefixes; text that is not a valid value is refused and never sent to the instrument. | `EngineeringUnitsTests.ParsesTime` `EngineeringUnitsTests.RejectsInvalidInput` `UnitsAndDiscoveryTests.NonsenseIsRejected` `ParameterTests.TextThatIsNotAValueIsNeverSent` `ViewModelTests.InvalidInputIsRejectedBeforeReachingTheInstrument` |
| REQ-VAL-02 | *Critical.* Values are sent at the instrument's resolution (times to the picosecond, levels to 10 mV) in the same form whatever the computer's language and number format. | `ProtocolTests.TimesAreSentToThePicosecond` `ProtocolTests.VoltsAreSentToTheHundredth` `ProtocolTests.IntegersAreSentInTheInvariantCulture` `EngineeringUnitsTests.WireFormatIgnoresTheCurrentCulture` `EngineeringUnitsTests.WireFormatKeepsPicosecondsAtTheTopOfTheRange` `SITE:OQ-02` |
| REQ-VAL-03 | A value shown by Tempo reads back as the same value. | `EngineeringUnitsTests.FormattedTimeParsesBackToTheSameValue` `UnitsAndDiscoveryTests.FormattedFrequenciesParseBack` `EngineeringUnitsTests.FormattingRoundsToOnePicosecond` |
| REQ-VAL-04 | *Critical.* A value outside its limits is refused with the limits; a value the instrument rejects shows the instrument's error and the value the instrument still holds, never the rejected one. | `ParameterTests.AValueOutsideTheLimitsSaysWhatTheyAre` `ParameterTests.AValueTheInstrumentRejectsShowsItsErrorAndWhatItStillHolds` `ViewModelTests.InstrumentErrorsAreShownOnTheFieldAndRevertTheValue` `SITE:OQ-04` |
| REQ-VAL-05 | A reply from the instrument that is not what was expected is reported, with what arrived. | `ClientTests.MalformedRepliesAreReported` `ProtocolTests.AReplyThatIsNotANumberSaysWhatArrived` `ProtocolTests.RepliesThatAreNotIntegersAreRejected` |

## Delays (DLY)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-DLY-01 | *Critical.* Each channel's reference and delay can be set; the value is written, read back from the instrument and recorded. | `ParameterTests.AValueIsParsedWrittenReadBackRecordedAndCanBeUndone` `PageViewModelTests.ADelayIsTypedWrittenRecordedAndCanBeUndone` `ClientSimulatorTests.DelayRoundTripsThroughTheWireFormat` `SITE:OQ-02` |
| REQ-DLY-02 | A change never leaves a channel linked to itself or in a loop of references. | `EditingToolsTests.DelayChangesAreOrderedSoNoChannelIsEverLinkedToItself` `SimulatorTests.LinksThatFormALoopAreRejected` `ClientTests.TimeFromT0FollowsReferencesAndStopsAtLoops` |
| REQ-DLY-03 | Each channel's time from T0 is shown, following its chain of references. | `PageViewModelTests.ADelayFromT0IsShownWhenKnown` `SimulatorTests.TimeFromT0FollowsTheChainOfReferences` |
| REQ-DLY-04 | The timing diagram shows the pulses the settings produce, repeated per cycle in burst mode, with labelled edges. | `ViewModelTests.EditingADelayWritesAndUpdatesTheTimingDiagram` `ViewModelTests.TheTimingDiagramRepeatsThePulsesWhileBurstModeIsOn` `ChannelLabelTests.TheTimingDiagramNamesLabelledEdges` |
| REQ-DLY-05 | Each channel can carry a label that is saved with the configuration and can be searched for across instruments. | `ChannelLabelTests.ALabelIsSavedInTheConfigurationAndShownWhenTheInstrumentConnectsAgain` `ChannelLabelTests.AllChannelsListsEveryConnectedInstrumentAndFindsChannelsByLabel` |
| REQ-DLY-06 | A delay scan steps a delay and puts the original value back; a scan with bad settings says why and does not start. | `EditingToolsTests.AScanStepsTheDelayAndPutsItBack` `EditingToolsTests.AScanWithBadSettingsSaysWhatIsWrongAndDoesNotStart` |

## Outputs, trigger and burst (OUT, TRG)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-OUT-01 | *Critical.* Amplitude, offset and polarity can be set for each output; the TTL and NIM presets give the levels they name; levels outside the output stage are refused. | `PageViewModelTests.TheTtlPresetGivesAFourVoltPositivePulse` `PageViewModelTests.TheNimPresetGivesANegativePulseFromZeroAndCanBeUndone` `ViewModelTests.OutputPresetsSetLevels` `SimulatorTests.AmplitudeAndOffsetTogetherMustStayWithinTheOutputStage` `SITE:OQ-03` |
| REQ-TRG-01 | *Critical.* In the single-shot external modes the trigger button arms the instrument and shows Ready until the external edge has fired; changing the source or disconnecting clears Ready. | `TriggerArmTests.ExternalSingleShotShowsArmThenReadyUntilTheEdgeArrives` `TriggerArmTests.ChoosingAnotherSourceCancelsReady` `TriggerArmTests.DisconnectingClearsReady` `ImprovementTests.TriggerButtonIsOnlyAvailableInSingleShotModes` `SITE:OQ-08` |
| REQ-TRG-02 | Prescalers, phases and burst settings are read and written, and the burst summary describes the train of cycles. | `PageViewModelTests.ThePrescalersReadEveryFactorAndPhase` `PageViewModelTests.OnlyTheOutputPrescalersHaveAPhase` `PageViewModelTests.TheBurstSummaryDescribesTheTrainOfCycles` `ViewModelTests.PrescalersSplitIntoTriggerInputAndOutputs` |

## Setups and configurations (SET)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-SET-01 | Reading a setup reads every section the instrument has. | `ClientTests.ReadingAWholeSetupGetsEverySection` `ViewModelTests.RefreshReadsEverySection` |
| REQ-SET-02 | *Critical.* A saved setup is kept in the configuration file and can be restored to the instrument; restoring reports its progress and stops at the first setting the instrument rejects, saying which. | `ConfigurationTests.SavedSetupsAreStoredInTheConfigurationFile` `ClientTests.ApplyingASetupReportsItsProgress` `ClientTests.ApplyingStopsAtTheFirstRejectedSetting` `ClientTests.ASetupCanBeRestoredOverChannelsLinkedWithNegativeDelays` `ClientSimulatorTests.SettingsSnapshotAppliesToAnotherInstrument` `SITE:OQ-05` |
| REQ-SET-03 | *Critical.* On connecting, an instrument whose settings differ from its saved setup is not changed until the user chooses; the differences are listed with both values; differences below the instrument's resolution are ignored. | `ConfigurationTests.ConnectingAsksWhichSettingsToUseWhenTheyDiffer` `ConfigurationTests.NoQuestionWhenTheInstrumentAlreadyMatches` `ConfigurationTests.RestoreOnConnectAppliesTheSavedSetupWithoutAsking` `SettingsAndProfilesTests.EachDifferenceIsNamedWithBothValues` `SettingsAndProfilesTests.DifferencesSmallerThanTheInstrumentsResolutionAreIgnored` `SITE:OQ-05` |
| REQ-SET-04 | Restoring a saved setup or importing a setup file shows what it would change first. | `EditingToolsTests.RestoringASavedSetupShowsWhatItWouldChange` `EditingToolsTests.ImportingASetupFileShowsWhatItWouldChange` |
| REQ-SET-05 | *Critical.* A different physical unit (another serial number) at a saved address is recognised and is not given the old unit's setup without the user's choice. | `ConfigurationOpeningTests.ADifferentUnitCanBeUsedInPlaceOfTheOldOne` `ConfigurationOpeningTests.CancellingLeavesADifferentUnitDisconnectedAndKeepsTheOldSerial` `ConfigurationOpeningTests.OnOpeningEachDifferentUnitCanBeSkippedOrTheRestCancelled` |
| REQ-SET-06 | A configuration from a newer release, or a file that is not a configuration, is refused; saving never leaves a half-written file; a damaged preferences file does not stop Tempo starting. | `SettingsAndProfilesTests.AConfigurationFromANewerReleaseIsRefused` `SettingsAndProfilesTests.AFileThatIsNotAConfigurationIsRefused` `SettingsAndProfilesTests.SavingCreatesTheFolderAndLeavesNoTemporaryFile` `ImprovementTests.SettingsRoundTripAndSurviveACorruptFile` |
| REQ-SET-07 | Closing with unsaved setups offers to save them. | `ConfigurationTests.ClosingWithUnsavedSetupsOffersToSave` |
| REQ-SET-08 | The instrument's own memory locations can be saved and recalled, and out-of-range locations are refused before sending. | `ClientSimulatorTests.SaveAndRecallUseInstrumentMemory` `ClientTests.MemoryLocationsAndPrescalerIndexesAreCheckedBeforeSending` |

## Monitoring and alerts (MON, FW)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-MON-01 | *Critical.* A connected instrument is checked every second; one that stops answering is shown as not responding and then lost, a dropped connection is shown at once, and the warning clears when it answers again. | `HeartbeatTests.ASilentInstrumentIsNotRespondingThenLost` `HeartbeatTests.ADroppedConnectionIsLostStraightAway` `HeartbeatTests.AnInstrumentThatAnswersAgainClearsTheWarning` `SITE:OQ-06` |
| REQ-MON-02 | *Critical.* Faults the instrument reports (PLL or rubidium unlock, a changed timebase such as a lost external reference) raise an alert, shown once until the instrument is back to normal. | `HeartbeatTests.FaultBitsRaiseAlerts` `HeartbeatTests.ALostExternalReferenceIsReported` `HeartbeatTests.TheAlertBarShowsEachProblemOnceAndClearsItWhenTheInstrumentIsBack` `SITE:OQ-07` |
| REQ-MON-03 | Changes made to the instrument other than by Tempo (front panel, another program) are reported. | `ClientTests.ChangesNotRecordedByTheirSenderAreReported` `SITE:OQ-10` |
| REQ-MON-04 | The communication log keeps every command and reply in order, and errors stay visible when background traffic is hidden. | `MvvmAndLogTests.TheLogKeepsEntriesInOrderAndShowsWhichWayEachWent` `MvvmAndLogTests.HidingTrafficKeepsConnectionEventsAndErrors` `ClientTests.BackgroundTrafficCanBeKeptOutOfTheLogButErrorsStillShow` |
| REQ-FW-01 | Commands an instrument's firmware lacks are recognised once, not sent again, and greyed out, without being mistaken for a lost connection. | `FirmwareCompatibilityTests.AMissingQueryIsRecognisedOnceAndThenNotSentAgain` `FirmwareCompatibilityTests.ASessionGreysOutWhatTheFirmwareLacksAndCarriesOn` `FirmwareCompatibilityTests.NoReplyAtAllIsStillALostConnection` |

## Audit trail (AUD)

These requirements make the audit trail usable as a quality record under ISO 9001:2015 clause 7.5.3 (protection,
retention and integrity of documented information).

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-AUD-01 | *Critical.* Every change Tempo makes to an instrument or configuration is recorded with time, user, computer, instrument name and serial number, setting, old and new value, optional reason and the software version; this includes resets and terminal commands. | `AuditTrailTests.ChangesOnThePagesAreRecordedWithOldAndNewValues` `MvvmAndLogTests.TheAuditLogFillsInWhoWhereAndWithWhat` `AuditTrailTests.ResetRecordsEachSettingItChanged` `AuditTrailTests.TerminalCommandsAndAnythingElseThatChangesTheInstrumentAreRecorded` `AuditTrailTests.ConfigurationChangesAreRecordedAndTheWindowShowsThem` `PageViewModelTests.TerminalChangesAreAuditedAndTellTheOtherPages` `SITE:OQ-09` |
| REQ-AUD-02 | Changes the instrument rejected, and reads, are not recorded as changes. | `AuditTrailTests.RejectedChangesAndReadsAreNotRecorded` `PageViewModelTests.TerminalRepliesAreShownAndQueriesAreNotAudited` |
| REQ-AUD-03 | *Critical.* Records are signed; an edited, removed or inserted record, recomputed hashes, re-signing with another key and removal of the key record are all found by the integrity check. | `AuditSigningTests.AnEditedValueIsFound` `AuditSigningTests.RecomputingTheHashesAfterAnEditNoLongerHidesIt` `AuditSigningTests.RemovingOrInsertingARecordIsFound` `AuditSigningTests.ReSigningWithAnotherKeyShowsAsADifferentKey` `AuditSigningTests.RemovingTheKeyRecordBreaksTheChain` `AuditTrailTests.ChangedOrRemovedRecordsAreFound` `SITE:OQ-09` |
| REQ-AUD-04 | *Critical.* Records are not lost when the audit folder cannot be written; they wait and are written when it is back. | `AuditTrailTests.RecordsWaitWhileTheFolderCannotBeWrittenAndAreNotLost` |
| REQ-AUD-05 | The signing key is kept between runs and can be read only by its owner. | `AuditSigningTests.TheKeyIsKeptBetweenRunsAndOnlyItsOwnerCanReadIt` |
| REQ-AUD-06 | The records on show can be downloaded as a tab-separated file, oldest first, and the download is itself recorded. | `AuditSigningTests.TheDownloadIsTabSeparatedOldestFirstUnderItsNotes` `AuditSigningTests.TheAuditTrailWindowDownloadsWhatIsOnShowAndRecordsIt` |

## User interface and help (UI)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-UI-01 | A control that cannot be used says why. | `UnavailableReasonTests.AnInstrumentThatIsNotConnectedSaysSo` `UnavailableReasonTests.AConnectedInstrumentExplainsWhyTriggerIsGreyedOut` `UnavailableReasonTests.ACommandGivesItsReasonOnlyWhileItCannotRun` |
| REQ-UI-02 | Changes can be undone and redone; a reset is undone in one step. | `EditingToolsTests.UndoPutsADelayBackAndRedoMakesTheChangeAgain` `EditingToolsTests.ResetIsUndoneInOneStep` |
| REQ-UI-03 | Every page and dialog of the released program opens in both themes without an error, on Windows and Linux. | `CI:UI smoke test` |
| REQ-UI-04 | The built-in user guide has every topic the program opens, and every link in it leads somewhere. | `HelpTests.TheBuiltInGuideHasEveryTopicTheProgramOpens` `HelpTests.EveryLinkInsideTheGuideLeadsSomewhere` `HelpTests.EveryPictureInTheGuideHasALightAndADarkVersion` |
| REQ-UI-05 | Terminal errors are shown and recorded. | `PageViewModelTests.TerminalErrorsAreShownAndRecorded` |

## Security (SEC)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-SEC-01 | The local document server that shows the quick reference card answers only this computer and serves nothing else. | `LocalDocumentServerTests.OnlyThisComputersAddressIsAnswered` `LocalDocumentServerTests.NothingElseIsServed` |
| REQ-SEC-02 | A release is not published while a dependency has a known vulnerability of high or critical severity. | `CI:Check dependencies` |

## Simulated instrument (SIM)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-SIM-01 | The simulated DG645 enforces the instrument's limits and resolution, so tests against it are meaningful, and every example in the command reference runs on it without error. | `SimulatorTests.AChannelCannotEndUpLaterThan2000Seconds` `SimulatorTests.DelaysAreKeptTo5Picoseconds` `SimulatorTests.LevelsAreKeptTo10Millivolts` `SimulatorTests.ItStartsWithTheFactoryDefaults` `ProtocolTests.EveryExampleRunsWithoutErrorOnTheSimulatedInstrument` |

## Release (REL)

| ID | Requirement | Verified by |
| --- | --- | --- |
| REQ-REL-01 | Every release is built from one commit on `main`, has the version 1.0.*number of commits on main* and the tag v1.0.*N*, and lists the SHA-256 checksum of every file. | `CI:Work out the version` `CI:Create release` `SITE:IQ-01` |
| REQ-REL-02 | A release is published only after the build, every automated test, the UI smoke test and the traceability check have passed, and carries its verification record and test results. | `CI:Test` `CI:Check traceability` `CI:Write the verification record` |

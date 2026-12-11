using System.Globalization;
using System.Net;
using StanfordController.Core.Discovery;
using StanfordController.Core.Units;
using StanfordController.Presentation.Mvvm;
using StanfordController.Presentation.ViewModels;

namespace StanfordController.Tests;

/// <summary>More of what people type into value fields, and finding instruments on the network.</summary>
public class UnitsAndDiscoveryTests
{
    [Theory]
    [InlineData("5 sec", 5)]
    [InlineData("1.5µs", 1.5e-6)] // micro sign
    [InlineData("1.5 μs", 1.5e-6)] // Greek mu
    [InlineData("−2 ns", -2e-9)] // minus sign
    [InlineData("1 ks", 1000)]
    [InlineData("  250ns  ", 250e-9)]
    [InlineData("1E-6", 1e-6)]
    [InlineData("1 S", 1)]
    [InlineData("1 us", 1e-6)] // no-break space
    [InlineData(".5 ms", 0.5e-3)]
    public void TimesCanBeTypedInManyWays(string text, double expected)
    {
        Assert.True(EngineeringUnits.TryParse(text, Quantity.Time, out var value));
        Assert.Equal(expected, value, Math.Abs(expected) * 1e-12 + 1e-24);
    }

    [Theory]
    [InlineData("10 kHz", 1e4)]
    [InlineData("10KHz", 1e4)]
    [InlineData("1 GHz", 1e9)]
    [InlineData("100 uHz", 1e-4)]
    [InlineData("2.5", 2.5)]
    public void FrequenciesCanBeTypedInManyWays(string text, double expected)
    {
        Assert.True(EngineeringUnits.TryParse(text, Quantity.Frequency, out var value));
        Assert.Equal(expected, value, expected * 1e-12);
    }

    [Theory]
    [InlineData("1,5", Quantity.Time)] // a decimal comma is not guessed at
    [InlineData("1 MS", Quantity.Time)] // megaseconds
    [InlineData("1 Gs", Quantity.Time)]
    [InlineData("5 pV", Quantity.Voltage)]
    [InlineData("1 pHz", Quantity.Frequency)]
    [InlineData("Infinity", Quantity.Time)]
    [InlineData("NaN", Quantity.Time)]
    [InlineData("1e400", Quantity.Time)]
    [InlineData("s", Quantity.Time)]
    [InlineData("-", Quantity.Time)]
    [InlineData("5 secs", Quantity.Time)]
    [InlineData(null, Quantity.Time)]
    [InlineData("1.5", Quantity.Integer)]
    [InlineData("abc", Quantity.Integer)]
    [InlineData("1,000", Quantity.Integer)]
    [InlineData("Infinity", Quantity.Integer)]
    public void NonsenseIsRejected(string? text, Quantity quantity) =>
        Assert.False(EngineeringUnits.TryParse(text, quantity, out _));

    [Theory]
    [InlineData("1e3", 1000)]
    [InlineData("-7", -7)]
    [InlineData("4.0", 4)]
    public void WholeNumbersMayBeWrittenLikeDecimals(string text, double expected)
    {
        Assert.True(EngineeringUnits.TryParse(text, Quantity.Integer, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(1e6, Quantity.Frequency, "1 MHz")]
    [InlineData(2.5e3, Quantity.Frequency, "2.5 kHz")]
    [InlineData(1e-4, Quantity.Frequency, "100 µHz")]
    [InlineData(-1.5e-6, Quantity.Time, "-1.5 µs")]
    [InlineData(0, Quantity.Time, "0 s")]
    [InlineData(1e-13, Quantity.Time, "0 ps")]
    [InlineData(1234.5, Quantity.Time, "1234.5 s")]
    [InlineData(0.8, Quantity.Voltage, "0.80 V")]
    [InlineData(-0.8, Quantity.Voltage, "-0.80 V")]
    [InlineData(42.4, Quantity.Integer, "42")]
    public void ValuesAreShownWithTheMostReadablePrefix(double value, Quantity quantity, string expected) =>
        Assert.Equal(expected, EngineeringUnits.Format(value, quantity));

    [Fact]
    public void AnUnknownValueIsShownAsADash() => Assert.Equal("—", EngineeringUnits.Format(double.NaN, Quantity.Time));

    [Fact]
    public void UnitSymbolsMatchTheQuantity()
    {
        Assert.Equal("s", EngineeringUnits.UnitSymbol(Quantity.Time));
        Assert.Equal("Hz", EngineeringUnits.UnitSymbol(Quantity.Frequency));
        Assert.Equal("V", EngineeringUnits.UnitSymbol(Quantity.Voltage));
        Assert.Equal(string.Empty, EngineeringUnits.UnitSymbol(Quantity.Integer));
    }

    [Theory]
    [InlineData(1e6)]
    [InlineData(123.456)]
    [InlineData(100e-6)]
    [InlineData(9_999_999.5)]
    public void FormattedFrequenciesParseBack(double hertz)
    {
        Assert.True(EngineeringUnits.TryParse(EngineeringUnits.Format(hertz, Quantity.Frequency), Quantity.Frequency, out var back));
        Assert.Equal(hertz, back, hertz * 1e-9);
    }

    private static List<string> Hosts(string address, int prefix) =>
        LanScanner.EnumerateHosts(new LocalNetwork("eth0", IPAddress.Parse(address), prefix)).Select(a => a.ToString()).ToList();

    [Fact]
    public void ASmallSubnetHasOnlyItsOtherHost() => Assert.Equal(["10.0.0.6"], Hosts("10.0.0.5", 30));

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    public void PointToPointAndSingleAddressNetworksAreNotScanned(int prefix) => Assert.Empty(Hosts("10.0.0.5", prefix));

    [Fact]
    public void ASubnetOfTheMaximumSizeIsScannedWhole()
    {
        var hosts = Hosts("10.0.4.10", 22);

        Assert.Equal(LanScanner.MaxHostsPerNetwork - 1, hosts.Count);
        Assert.Equal("10.0.4.1", hosts[0]);
        Assert.Equal("10.0.7.254", hosts[^1]);
        Assert.DoesNotContain("10.0.4.10", hosts);
    }

    [Fact]
    public void ASubnetOneSizeLargerIsNarrowed()
    {
        var hosts = Hosts("10.0.4.10", 21);

        Assert.Equal(253, hosts.Count);
        Assert.All(hosts, h => Assert.StartsWith("10.0.4.", h));
    }

    [Theory]
    [InlineData("Stanford Research Systems,DG645,s/n001234,ver1.14.10E", true, "DG645", "s/n001234")]
    [InlineData("Keysight Technologies,33500B,MY123,1.0", false, "33500B", "MY123")]
    [InlineData("SomeDevice", false, "SomeDevice", "")]
    [InlineData("Vendor,dg645", true, "dg645", "")]
    public void AnAnswerIsReadAsModelAndSerial(string identity, bool isDg645, string model, string serial)
    {
        var found = new DiscoveredInstrument("10.0.0.2", 5025, identity);

        Assert.Equal(isDg645, found.IsDg645);
        Assert.Equal(model, found.Model);
        Assert.Equal(serial, found.SerialNumber);
    }

    [Fact]
    public async Task ScanningNothingFindsNothing()
    {
        var reports = 0;
        var found = await LanScanner.ScanAsync([], progress: new Progress<(int, int)>(_ => reports++));

        Assert.Empty(found);
        Assert.Equal(0, reports);
    }

    [Fact]
    public async Task AScanFindsTheInstrumentAndListsEachAddressOnce()
    {
        await using var server = new FakeInstrumentServer();

        var found = await LanScanner.ScanAsync([IPAddress.Loopback, IPAddress.Loopback], server.Port, TimeSpan.FromSeconds(2));

        var instrument = Assert.Single(found);
        Assert.Equal("127.0.0.1", instrument.Address);
        Assert.Equal(server.Port, instrument.Port);
        Assert.True(instrument.IsDg645);
    }

    [Fact]
    public async Task ACancelledScanStops()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LanScanner.ScanAsync([IPAddress.Loopback], 1, TimeSpan.FromSeconds(1), cancellationToken: cancel.Token));
    }

    [Fact]
    public async Task CheckingOneAddressAddsWhatAnswersOnce()
    {
        await using var server = new FakeInstrumentServer();
        var discovery = new DiscoveryViewModel
        {
            PortText = server.Port.ToString(CultureInfo.InvariantCulture),
            ProbeAddress = "127.0.0.1",
        };
        var probe = (AsyncRelayCommand)discovery.ProbeCommand;

        await probe.ExecuteAsync();
        await probe.ExecuteAsync();

        var found = Assert.Single(discovery.Results);
        Assert.True(found.IsDg645);
        Assert.Same(found, discovery.Selected);
        Assert.Equal("Found 1 DG645. Select one and choose Add.", discovery.StatusText);
        Assert.False(discovery.IsScanning);
        Assert.Equal(1, discovery.Progress);
        Assert.False(discovery.CancelCommand.CanExecute(null));
    }

    [Fact]
    public void CheckingAnAddressNeedsOneTypedIn()
    {
        var discovery = new DiscoveryViewModel();

        Assert.False(discovery.ProbeCommand.CanExecute(null));
        Assert.Equal("Type the instrument's IP address or host name first.", ((IExplainUnavailable)discovery.ProbeCommand).UnavailableReason);

        discovery.ProbeAddress = "10.0.0.5";
        Assert.True(discovery.ProbeCommand.CanExecute(null));
    }

    [Fact]
    public async Task NothingAnsweringSaysWhatToCheck()
    {
        var discovery = new DiscoveryViewModel { PortText = "1", ProbeAddress = "127.0.0.1" };

        await ((AsyncRelayCommand)discovery.ProbeCommand).ExecuteAsync();

        Assert.Empty(discovery.Results);
        Assert.Null(discovery.Selected);
        Assert.StartsWith("No instruments answered.", discovery.StatusText);
    }
}

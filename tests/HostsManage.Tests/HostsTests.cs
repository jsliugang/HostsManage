using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using HostsManage.Models;
using HostsManage.Services;
using Xunit;

namespace HostsManage.Tests;

public sealed class HostsTests
{
    private static readonly TextFileFormat CrLfUtf8 = new(TextFileEncodingKind.Utf8, "\r\n", true);

    [Fact]
    public void Parser_RoundTripsHeaderCommentsAndDisabledEntry()
    {
        const string text =
            "# Header\r\n" +
            "#\r\n" +
            "192.168.1.10 api.local # API\r\n" +
            HostsParser.DisabledPrefix + "127.0.0.1 old.local\r\n" +
            "\r\n" +
            "# tail\r\n";

        var document = HostsParser.Parse(text, CrLfUtf8, @"C:\hosts", "hash", DateTime.UtcNow);

        Assert.Equal(2, document.Entries.Count);
        Assert.True(document.Entries[0].IsEnabled);
        Assert.Equal("api.local", document.Entries[0].HostNames);
        Assert.Equal("API", document.Entries[0].Comment);
        Assert.False(document.Entries[1].IsEnabled);
        Assert.Equal(text, document.BuildText());
    }

    [Fact]
    public void Parser_EnablingDisabledEntryRemovesMarker()
    {
        const string text = HostsParser.DisabledPrefix + "127.0.0.1 old.local # note\r\n";
        var document = HostsParser.Parse(text, CrLfUtf8, @"C:\hosts", "hash", DateTime.UtcNow);

        var entry = Assert.Single(document.Entries);
        entry.IsEnabled = true;
        entry.IsModified = true;
        var output = document.BuildText();

        Assert.DoesNotContain(HostsParser.DisabledPrefix, output);
        Assert.Contains("127.0.0.1\told.local # note", output);
    }

    [Fact]
    public void Parser_PreservesTrailingCommentsAndNoFinalNewline()
    {
        const string text = "127.0.0.1 local.test\n# keep me";
        var format = new TextFileFormat(TextFileEncodingKind.Utf8, "\n", false);
        var document = HostsParser.Parse(text, format, "hosts", "hash", DateTime.UtcNow);

        Assert.Single(document.Entries);
        Assert.Equal("# keep me", Assert.Single(document.TrailingLines));
        Assert.Equal(text, document.BuildText());
    }

    [Fact]
    public void Validator_NormalizesNamesAndRejectsWildcard()
    {
        Assert.True(HostsValidator.TryNormalizeHostNames(" API.local,www.api.local ", out var normalized, out var names, out _));
        Assert.Equal("api.local www.api.local", normalized);
        Assert.Equal(2, names.Count);
        Assert.Equal("www.api.local", normalized.Split(' ')[1]);

        Assert.False(HostsValidator.TryNormalizeHostNames("*.example.local", out _, out _, out var error));
        Assert.Contains("格式不正确", error);
    }

    [Fact]
    public void Validator_DetectsConflictAndDuplicateMapping()
    {
        var first = new HostsEntry { IpAddress = "127.0.0.1", HostNames = "api.local", IsEnabled = true };
        var second = new HostsEntry { IpAddress = "192.168.1.10", HostNames = "api.local", IsEnabled = true };

        var conflicts = HostsValidator.AnalyzeConflicts(new[] { first, second });
        Assert.True(conflicts.ContainsKey(first.Id));
        Assert.True(conflicts.ContainsKey(second.Id));

        var error = HostsValidator.ValidateEntry(second, new[] { first, second });
        Assert.NotNull(error);
        Assert.Contains("已映射", error);
    }

    [Fact]
    public void Fody_InjectsInotifyPropertyChangedIntoModels()
    {
        Assert.True(typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(HostsEntry)));
        Assert.True(typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(NginxSite)));

        var entry = new HostsEntry();
        var raised = new List<string?>();
        var notifier = Assert.IsAssignableFrom<INotifyPropertyChanged>(entry);
        notifier.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        entry.IpAddress = "127.0.0.2";
        Assert.Contains(nameof(HostsEntry.IpAddress), raised);
    }

    [Fact]
    public void TextCodec_DetectsBomAndSplitsLines()
    {
        var format = new TextFileFormat(TextFileEncodingKind.Utf8Bom, "\r\n", true);
        var bytes = format.Encode("127.0.0.1 test.local\r\n");
        var detected = TextFileFormat.Detect(bytes);
        var decoded = detected.Decode(bytes);

        Assert.Equal(TextFileEncodingKind.Utf8Bom, detected.Encoding);
        Assert.Equal("127.0.0.1 test.local\r\n", decoded);
        Assert.Equal("\r\n", detected.NewLine);
        Assert.True(detected.EndsWithNewLine);

        var lines = TextFileCodec.SplitLines("a\r\nb\r\n", out var ends);
        Assert.Equal(new List<string> { "a", "b" }, lines);
        Assert.True(ends);
    }

    [Fact]
    public void Entries_CanRepresentIpv6()
    {
        Assert.True(IPAddress.TryParse("2606:50c0:8003::154", out var address));
        Assert.Equal(AddressFamily.InterNetworkV6, address.AddressFamily);
    }
}

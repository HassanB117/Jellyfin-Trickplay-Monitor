using System.Xml;
using System.Xml.Serialization;
using Jellyfin.Plugin.TrickplayMonitor.Configuration;
using Jellyfin.Plugin.TrickplayMonitor.Models;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class PluginConfigurationSerializationTests
{
    [Fact]
    public void HistoryRoundTripsThroughXmlConfiguration()
    {
        var expected = new PluginConfiguration
        {
            History =
            [
                new TrickplayHistoryEntry
                {
                    ItemId = Guid.Parse("d6baaf76-41c3-42c8-8497-2ca758b20f5e"),
                    ItemName = "Movie",
                    ProductionYear = 2026,
                    StartedAtUtc = new DateTimeOffset(2026, 8, 16, 12, 0, 0, TimeSpan.Zero),
                    FinishedAtUtc = new DateTimeOffset(2026, 8, 16, 12, 5, 0, TimeSpan.Zero),
                    DurationSeconds = 300,
                    Result = "Completed",
                    Widths = [320, 640]
                }
            ]
        };
        var serializer = new XmlSerializer(typeof(PluginConfiguration));

        using var writer = new StringWriter();
        serializer.Serialize(writer, expected);
        using var textReader = new StringReader(writer.ToString());
        using var reader = XmlReader.Create(
            textReader,
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var actual = Assert.IsType<PluginConfiguration>(serializer.Deserialize(reader));

        var entry = Assert.Single(actual.History);
        Assert.Equal(expected.History[0].ItemId, entry.ItemId);
        Assert.Equal("Movie", entry.ItemName);
        Assert.Equal("Completed", entry.Result);
        Assert.Equal([320, 640], entry.Widths);
        Assert.Equal(expected.History[0].StartedAtUtc, entry.StartedAtUtc);
        Assert.Equal(expected.History[0].FinishedAtUtc, entry.FinishedAtUtc);
    }

    [Fact]
    public void LegacyHistoryLoadsWithoutNewFieldsOrSerializedTimestamps()
    {
        const string xml = """
            <PluginConfiguration>
              <History>
                <TrickplayHistoryEntry>
                  <ItemName>Legacy movie</ItemName>
                  <StartedAtUtc />
                  <FinishedAtUtc />
                  <Result>Completed</Result>
                  <Widths><int>320</int></Widths>
                </TrickplayHistoryEntry>
              </History>
            </PluginConfiguration>
            """;
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

        var configuration = Assert.IsType<PluginConfiguration>(serializer.Deserialize(reader));

        Assert.Equal("Legacy movie", Assert.Single(configuration.History).ItemName);
        Assert.Empty(configuration.InFlight);
    }
}

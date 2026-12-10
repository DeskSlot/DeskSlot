using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// The data inventory: complete against the data model, the document in docs/ current,
/// the retention periods from the settings, and no personal or real data in the texts.
/// </summary>
public class DataInventoryTests
{
    private static readonly string DocPath = Path.Combine(InlineStyleTests.RepoRoot(), "docs", "GEGEVENSOVERZICHT.md");

    private static IEnumerable<StoredColumns> Listed() =>
        DataInventory.Processings.SelectMany(p => p.Storage).Concat(DataInventory.WithoutPersonalData.Select(x => x.Storage));

    [Fact]
    public void Every_table_and_column_of_the_data_model_is_in_the_inventory_and_nothing_more()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=:memory:").Options);
        var model = db.Model.GetEntityTypes()
            .SelectMany(e => e.GetProperties().Select(p => $"{e.GetTableName()}.{p.GetColumnName()}"))
            .ToHashSet();
        var listed = Listed().SelectMany(s => s.Columns.Select(c => $"{s.Table}.{c}")).ToList();

        var twice = listed.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(twice.Count == 0, "Twee keer in het gegevensoverzicht: " + string.Join(", ", twice));
        var missing = model.Except(listed).OrderBy(x => x).ToList();
        Assert.True(missing.Count == 0,
            "Niet in het gegevensoverzicht (DeskSlot.Core/DataInventory.cs): neem ze op bij een verwerking, of bewust bij 'Tabellen zonder persoonsgegevens': "
            + string.Join(", ", missing));
        var extra = listed.Except(model).OrderBy(x => x).ToList();
        Assert.True(extra.Count == 0, "In het gegevensoverzicht, maar niet in het datamodel: " + string.Join(", ", extra));
    }

    [Fact]
    public void The_document_in_docs_is_generated_from_the_current_inventory()
    {
        var expected = DataInventory.Markdown().Replace("\r\n", "\n");
        var actual = File.Exists(DocPath) ? File.ReadAllText(DocPath).Replace("\r\n", "\n").TrimStart('﻿') : "";
        Assert.True(expected == actual,
            "docs/GEGEVENSOVERZICHT.md is niet actueel. Maak het opnieuw in de projectmap met: dotnet run --project tools/MakePdf");
    }

    [Fact]
    public void The_retention_periods_on_the_page_come_from_the_settings()
    {
        var d = DataInventory.Build(InventoryValues.Standard with { RetentionMonths = 18, AuditMonths = 24, DailyBackupDays = 7, CopyBackupDays = 60, RetentionAuto = true, RetentionTime = "03:15" });
        var reservations = d.Processings.Single(p => p.Id == "reserveringen");
        Assert.Contains("18 maanden", reservations.Retention);
        Assert.Contains("aan, elke nacht om 03:15", reservations.Cleanup);
        Assert.Contains("24 maanden", d.Processings.Single(p => p.Id == "auditlog").Retention);
        var backups = d.Processings.Single(p => p.Id == "backups").Retention;
        Assert.Contains("7 dagen", backups);
        Assert.Contains("60 dagen", backups);
        var first = d.Settings[0];
        Assert.Equal("18 maanden", first.Value);
        Assert.Contains("afwijkend van de standaard (12 maanden)", first.Note);
        Assert.Equal("standaard", DataInventory.Build(InventoryValues.Standard).Settings[0].Note);
        // The standard and the range are always named (FO 12.3).
        Assert.Contains("bewaartermijn is standaard 12 maanden, instelbaar van 3 tot en met 60 maanden", d.RetentionNote);
        Assert.Contains("3 tot en met 60 maanden", d.RetentionNote);
    }

    [Fact]
    public void Every_placeholder_is_filled_and_every_processing_is_complete()
    {
        var json = JsonSerializer.Serialize(DataInventory.Build(InventoryValues.Standard));
        Assert.DoesNotMatch(@"\{[A-Za-z]+\}", json);
        Assert.Equal(DataInventory.Processings.Count, DataInventory.Processings.Select(p => p.Id).Distinct().Count());
        foreach (var p in DataInventory.Processings)
        {
            Assert.All(p.Items, x => Assert.False(string.IsNullOrWhiteSpace(x.Text), $"{p.Id}: {x.Label} is leeg"));
            Assert.False(string.IsNullOrWhiteSpace(p.Basis), p.Id);
        }
        // What the assignment names, at least.
        foreach (var id in new[] { "reserveringen", "holds", "gebruikers", "people", "agenda", "uitzonderingen", "auditlog", "lokaal", "sessies", "claims", "logs", "geheugen", "rapporten", "backups" })
            Assert.Contains(DataInventory.Processings, p => p.Id == id);
    }

    [Fact]
    public void The_texts_hold_no_personal_or_real_data()
    {
        var all = JsonSerializer.Serialize(DataInventory.Build(InventoryValues.Standard), new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
                  + DataInventory.Markdown();
        foreach (var pattern in new[]
        {
            @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",        // e-mail address
            @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b",                // IP address
            @"S-1-5-21-\d",                                           // SID
            @"https?://",                                              // address of a server
            @"(?i)\b[a-z0-9-]+\.(nl|com|org|net|local|lan)\b"         // host or domain name
        })
        {
            var m = Regex.Match(all.Replace("ASP.NET", "ASP-NET"), pattern);
            Assert.False(m.Success, $"Gevonden: '{m.Value}' (patroon {pattern})");
        }
    }
}

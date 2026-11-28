// -----------------------------------------------------------------------
// <copyright file="ExcelHistoryReader.cs" company="MonzoManager">
// Copyright (c) MonzoManager. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MonzoManager.Services;

/// <summary>
/// Reads monthly balance tables from Excel workbooks using stored cell values.
/// </summary>
internal static class ExcelHistoryReader
{
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    internal static IReadOnlyList<MonthlySnapshot> Read(Stream input)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > 2000 || archive.Entries.Sum(entry => entry.Length) > 64 * 1024 * 1024)
        {
            throw new InvalidDataException("The expanded workbook exceeds the 64 MB import limit.");
        }

        XElement workbook = Load(archive.GetEntry("xl/workbook.xml")
            ?? throw new InvalidDataException("Choose a valid Excel .xlsx workbook."));
        bool date1904 = (string?)workbook.Element(Sheet + "workbookPr")?.Attribute("date1904") is "1" or "true";
        string[] strings = archive.GetEntry("xl/sharedStrings.xml") is { } shared
            ? Load(shared).Elements(Sheet + "si").Select(item => string.Concat(item.Descendants(Sheet + "t").Select(text => text.Value))).ToArray()
            : [];
        var snapshots = new SortedDictionary<DateOnly, MonthlySnapshot>();
        foreach (ZipArchiveEntry entry in archive.Entries.Where(entry =>
            entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            XElement[] rows = Load(entry).Element(Sheet + "sheetData")?.Elements(Sheet + "row").ToArray() ?? [];
            for (int index = 0; index < rows.Length; index++)
            {
                XElement[] cells = rows[index].Elements(Sheet + "c").ToArray();
                XElement? label = cells.FirstOrDefault(cell => Value(cell, strings).Trim().Equals("Asset", StringComparison.OrdinalIgnoreCase));
                if (label is null)
                {
                    continue;
                }

                int labelColumn = Column(label);
                var shares = new Dictionary<int, decimal>();
                foreach (XElement row in rows.Skip(index + 1))
                {
                    XElement? first = row.Elements(Sheet + "c").FirstOrDefault(cell => Column(cell) == labelColumn);
                    string rowName = first is null ? "" : Value(first, strings).Trim();
                    if (rowName.Equals("Asset", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    if (!rowName.Equals("Total", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (string formula in row.Elements(Sheet + "c").Select(cell => cell.Element(Sheet + "f")?.Value ?? ""))
                    {
                        foreach (Match match in Regex.Matches(formula, @"\$?[A-Z]+\$?(\d+)\s*\*\s*(0?\.\d+|1(?:\.0+)?)\b",
                            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                        {
                            shares[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] =
                                decimal.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                        }
                    }
                    break;
                }
                var columns = cells.Where(cell => Column(cell) > labelColumn && Value(cell, strings).Length > 0)
                    .Select(cell => (Column: Column(cell), Month: Month(cell, strings, date1904))).ToArray();
                if (columns.Length == 0)
                {
                    continue;
                }

                var csv = new StringBuilder("Asset," + string.Join(",", columns.Select(column => column.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture))) + "\n");
                bool hasBalances = false;
                int balanceRows = 0;
                var populatedCounts = new Dictionary<int, int>();
                var populated = new HashSet<int>();
                var reportedTotals = new Dictionary<DateOnly, decimal>();
                for (int next = index + 1; next < rows.Length; next++)
                {
                    var values = rows[next].Elements(Sheet + "c").ToDictionary(Column);
                    string name = values.TryGetValue(labelColumn, out XElement? nameCell) ? Value(nameCell, strings).Trim() : "";
                    if (name.Length == 0 || name.Equals("Asset", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    if (name.Equals("Net Change", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("Monthly Change", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    bool total = name.Equals("Total", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("Net Worth", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("Total Net Worth", StringComparison.OrdinalIgnoreCase);
                    if (!total)
                    {
                        balanceRows++;
                    }
                    var fields = new List<string> { Quote(name) };
                    foreach (var column in columns)
                    {
                        string value = values.TryGetValue(column.Column, out XElement? cell) ? Value(cell, strings) : "";
                        if (total && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal reportedTotal))
                        {
                            reportedTotals[column.Month] = reportedTotal;
                        }
                        if (!total && int.TryParse((string?)rows[next].Attribute("r"), out int rowNumber)
                            && shares.TryGetValue(rowNumber, out decimal share)
                            && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal fullAmount))
                        {
                            value = (fullAmount * share).ToString(CultureInfo.InvariantCulture);
                        }
                        if (cell?.Element(Sheet + "f") is not null && value.Length == 0 && !total)
                        {
                            throw new InvalidDataException("A balance formula has no saved result. Recalculate and save the workbook in Excel, then import again.");
                        }

                        if (!total && value.Length > 0)
                        {
                            populated.Add(column.Column);
                            populatedCounts[column.Column] = populatedCounts.GetValueOrDefault(column.Column) + 1;
                            hasBalances = true;
                        }

                        fields.Add(Quote(value));
                    }

                    csv.AppendLine(string.Join(",", fields));
                    if (total)
                    {
                        break;
                    }
                }

                if (!hasBalances)
                {
                    continue;
                }

                using var data = new MemoryStream(Encoding.UTF8.GetBytes(csv.ToString()));
                int lastComplete = columns.Where(column => populatedCounts.GetValueOrDefault(column.Column) == balanceRows)
                    .Select(column => column.Column).DefaultIfEmpty(0).Max();
                foreach (MonthlySnapshot snapshot in MonthlyHistoryService.ReadSpreadsheet(data)
                    .Where(snapshot => columns.Any(column => column.Month == snapshot.Month
                        && populated.Contains(column.Column) && column.Column <= lastComplete)))
                {
                    if (reportedTotals.TryGetValue(snapshot.Month, out decimal reportedTotal)
                        && Math.Abs(snapshot.NetWorth - reportedTotal) > 0.01m)
                    {
                        throw new InvalidDataException($"The balance rows do not match the reported total for {snapshot.Month:MMM yyyy}. Check ownership weights and formulas before importing.");
                    }
                    if (snapshots.TryGetValue(snapshot.Month, out MonthlySnapshot? existing)
                        && !Equivalent(existing, snapshot))
                    {
                        throw new InvalidDataException($"The workbook has different balances for {snapshot.Month:MMM yyyy} in multiple tables. Make those entries agree before importing.");
                    }

                    snapshots[snapshot.Month] = snapshot;
                }
            }
        }

        return snapshots.Count > 0 ? snapshots.Values.ToArray()
            : throw new InvalidDataException("No balance tables were found. Use an Asset heading followed by month columns and named balance rows.");
    }

    private static bool Equivalent(MonthlySnapshot first, MonthlySnapshot second) =>
        first.NetWorth == second.NetWorth
        && first.Balances.OrderBy(balance => balance.Name, StringComparer.Ordinal).SequenceEqual(
            second.Balances.OrderBy(balance => balance.Name, StringComparer.Ordinal));

    private static XElement Load(ZipArchiveEntry entry)
    {
        using Stream stream = entry.Open();
        using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 64 * 1024 * 1024,
        });
        return XElement.Load(reader);
    }

    private static string Value(XElement cell, string[] strings)
    {
        string value = cell.Element(Sheet + "v")?.Value ?? "";
        return (string?)cell.Attribute("t") switch
        {
            "s" => int.TryParse(value, out int index) && index >= 0 && index < strings.Length
                ? strings[index] : throw new InvalidDataException("The workbook contains an invalid shared string."),
            "inlineStr" => string.Concat(cell.Descendants(Sheet + "t").Select(text => text.Value)),
            "e" => throw new InvalidDataException("The workbook contains an Excel error. Correct its formulas and save before importing."),
            _ => value,
        };
    }

    private static DateOnly Month(XElement cell, string[] strings, bool date1904)
    {
        string value = Value(cell, strings);
        if (decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal serial)
            && serial is >= 1 and < 2957000)
        {
            DateTime date = DateTime.FromOADate((double)serial + (date1904 ? 1462 : 0));
            return new DateOnly(date.Year, date.Month, 1);
        }

        string[] formats = ["MMM yyyy", "MMMM yyyy", "MMM-yy", "MMM-yyyy", "yyyy-MM", "yyyy-MM-dd", "d/M/yyyy"];
        if (DateTime.TryParseExact(value, formats, CultureInfo.GetCultureInfo("en-GB"), DateTimeStyles.AllowWhiteSpaces, out DateTime parsed))
        {
            return new DateOnly(parsed.Year, parsed.Month, 1);
        }

        throw new InvalidDataException("A balance table has an unrecognised month heading.");
    }

    private static int Column(XElement cell)
    {
        string reference = (string?)cell.Attribute("r") ?? throw new InvalidDataException("A workbook cell has no reference.");
        int column = 0;
        foreach (char letter in reference.TakeWhile(char.IsAsciiLetterUpper))
        {
            column = checked(column * 26 + letter - 'A' + 1);
        }

        return column;
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}

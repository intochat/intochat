using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtCraft.Software.Suite.Internal.Codecs;
using Reqnroll;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

[Binding]
public sealed class GridCraftExcelSteps
{
    private GridCraftWorkbook? _workbook;
    private byte[]? _xlsxBytes;

    [Given("a CSV file {string} with rows:")]
    public void GivenCsvFileWithRows(string fileName, Table table)
    {
        _ = fileName;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', table.Header));
        foreach (var row in table.Rows)
        {
            sb.AppendLine(string.Join(',', table.Header.Select(h => row[h])));
        }

        _workbook = GridCraftWorkbook.LoadCsv(sb.ToString());
    }

    [When("I set cell {string} to {string}")]
    public void WhenSetCell(string address, string rawValue)
        => _workbook!.SetCell(address, rawValue);

    [Then("cell {string} evaluates to {double}")]
    public void ThenCellEvaluatesTo(string address, double expected)
        => Assert.Equal(expected, _workbook!.EvaluateNumeric(address), precision: 6);

    [When("I export the workbook to {string}")]
    public void WhenExportWorkbook(string outputName)
    {
        _ = outputName;
        _xlsxBytes = _workbook!.ExportXlsxBytes();
    }

    [Then("the exported xlsx archive contains worksheet formulas {string} and {string} with cached values {string} and {string}")]
    public void ThenExportedXlsxContainsFormulasAndValues(
        string formula1,
        string formula2,
        string value1,
        string value2)
    {
        Assert.NotNull(_xlsxBytes);
        using var ms = new MemoryStream(_xlsxBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheetEntry);
        using (var stream = sheetEntry.Open())
        {
            var doc = XDocument.Load(stream);
            var xml = doc.ToString();
            Assert.Contains($">{formula1}<", xml, StringComparison.Ordinal);
            Assert.Contains($">{formula2}<", xml, StringComparison.Ordinal);
            Assert.Contains($">{value1}<", xml, StringComparison.Ordinal);
            Assert.Contains($">{value2}<", xml, StringComparison.Ordinal);
        }

        var stylesEntry = zip.GetEntry("xl/styles.xml");
        Assert.NotNull(stylesEntry);
        using (var stylesStream = stylesEntry.Open())
        {
            var stylesDoc = XDocument.Load(stylesStream);
            Assert.Equal("styleSheet", stylesDoc.Root?.Name.LocalName);
        }

        var contentTypesEntry = zip.GetEntry("[Content_Types].xml");
        Assert.NotNull(contentTypesEntry);
        using (var ctStream = contentTypesEntry.Open())
        {
            Assert.Contains("/xl/styles.xml", XDocument.Load(ctStream).ToString(), StringComparison.Ordinal);
        }

        var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        Assert.NotNull(relsEntry);
        using var relsStream = relsEntry.Open();
        Assert.Contains("styles.xml", XDocument.Load(relsStream).ToString(), StringComparison.Ordinal);
    }
}

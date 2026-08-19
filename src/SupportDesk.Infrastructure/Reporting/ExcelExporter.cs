using ClosedXML.Excel;
using SupportDesk.Application.Services;

namespace SupportDesk.Infrastructure.Reporting;

public sealed class ExcelExporter : IExcelExporter
{
    public byte[] Export(ReportResult report)
    {
        using var workbook = new XLWorkbook();
        var sheetName = report.Title.Length > 31 ? report.Title[..31] : report.Title;
        var sheet = workbook.Worksheets.Add(sheetName);

        for (var c = 0; c < report.Columns.Count; c++)
        {
            sheet.Cell(1, c + 1).Value = report.Columns[c];
            sheet.Cell(1, c + 1).Style.Font.Bold = true;
        }

        for (var r = 0; r < report.Rows.Count; r++)
        {
            var row = report.Rows[r];
            for (var c = 0; c < row.Count; c++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (row[c])
                {
                    case null:
                        break;
                    case int i:
                        cell.Value = i;
                        break;
                    case long l:
                        cell.Value = l;
                        break;
                    case double d:
                        cell.Value = d;
                        break;
                    case decimal m:
                        cell.Value = m;
                        break;
                    case DateTime dt:
                        cell.Value = dt;
                        break;
                    default:
                        cell.Value = row[c]!.ToString();
                        break;
                }
            }
        }

        sheet.Columns().AdjustToContents(1, Math.Min(report.Rows.Count + 1, 100));
        sheet.SheetView.FreezeRows(1);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}

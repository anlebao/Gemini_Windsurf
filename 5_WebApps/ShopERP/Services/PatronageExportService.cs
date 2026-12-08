using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// CEE CE-2.2 (2026-12-21): Xuất Excel báo cáo patronage (Đ86.3a) —
    /// "minh họa, chưa quyết toán" watermark rõ trên sheet.
    /// </summary>
    public class PatronageExportService
    {
        public byte[] ExportPatronage(PatronageReportApiDto report)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using ExcelPackage package = new();
            var ws = package.Workbook.Worksheets.Add("Patronage");

            ws.Cells[1, 1].Value = $"BÁO CÁO PATRONAGE — HTX (từ {report.From:dd/MM/yyyy} đến {report.To:dd/MM/yyyy})";
            ws.Cells[1, 1].Style.Font.Bold = true;
            ws.Cells[1, 1].Style.Font.Size = 14;
            ws.Cells[2, 1].Value = report.IsEstimate
                ? $"MINH HỌA — CHƯA QUYẾT TOÁN (theo NQ {report.ResolutionRef})"
                : "MINH HỌA — CHƯA CÓ NGHỊ QUYẾT PHÂN PHỐI";
            ws.Cells[2, 1].Style.Font.Italic = true;
            ws.Cells[2, 1].Style.Font.Color.SetColor(System.Drawing.Color.DarkRed);
            ws.Cells[3, 1].Value = $"Weights: usage {report.UsageWeight:P0} / labor {report.LaborWeight:P0} · Computed: {report.ComputedAt:dd/MM/yyyy HH:mm}";

            var headers = new[]
            {
                "Mã thành viên", "Usage (VNĐ)", "Usage %", "Labor (VNĐ)", "Labor %",
                "Weighted %", "Quyền lợi minh họa (VNĐ)"
            };
            for (var c = 0; c < headers.Length; c++)
            {
                var cell = ws.Cells[5, c + 1];
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.PatternType = ExcelFillStyle.Solid;
                cell.Style.Fill.BackgroundColor.SetColor(System.Drawing.Color.LightGray);
            }

            var row = 6;
            foreach (var r in report.Rows)
            {
                ws.Cells[row, 1].Value = r.MemberNumber;
                ws.Cells[row, 2].Value = (double)r.UsageAmount;
                ws.Cells[row, 3].Value = (double)r.UsageShare;
                ws.Cells[row, 4].Value = (double)r.LaborAmount;
                ws.Cells[row, 5].Value = (double)r.LaborShare;
                ws.Cells[row, 6].Value = (double)r.WeightedShare;
                if (r.EstimatedAmount.HasValue)
                    ws.Cells[row, 7].Value = (double)r.EstimatedAmount.Value;
                row++;
            }
            ws.Cells[6, 2, row - 1, 2].Style.Numberformat.Format = "#,##0";
            ws.Cells[6, 7, row - 1, 7].Style.Numberformat.Format = "#,##0";
            ws.Cells[6, 3, row - 1, 3].Style.Numberformat.Format = "0.0%";
            ws.Cells[6, 5, row - 1, 5].Style.Numberformat.Format = "0.0%";
            ws.Cells[6, 6, row - 1, 6].Style.Numberformat.Format = "0.0%";
            ws.Cells[row + 1, 1].Value = "Tổng usage:";
            ws.Cells[row + 1, 2].Value = (double)report.TotalUsage;
            ws.Cells[row + 1, 2].Style.Numberformat.Format = "#,##0";
            ws.Cells[row + 2, 1].Value = "Tổng labor:";
            ws.Cells[row + 2, 2].Value = (double)report.TotalLabor;
            ws.Cells[row + 2, 2].Style.Numberformat.Format = "#,##0";
            ws.Cells.AutoFitColumns();
            return package.GetAsByteArray();
        }
    }
}

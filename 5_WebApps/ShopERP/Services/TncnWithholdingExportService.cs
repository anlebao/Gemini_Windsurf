using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// A1 TNCN (2026-12-08): Xuất Excel báo cáo khấu trừ TNCN tại nguồn —
    /// phục vụ kê khai/quyết toán thuế TNCN (TT 111/2013 sửa TT 92/2015).
    /// </summary>
    public class TncnWithholdingExportService
    {
        public byte[] Export(TncnReportDto report, string tenantName, DateTime from, DateTime to)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using ExcelPackage package = new();
            var ws = package.Workbook.Worksheets.Add("TNCN");

            ws.Cells[1, 1].Value = $"BÁO CÁO KHẤU TRỪ THUẾ TNCN TẠI NGUỒN — {tenantName}";
            ws.Cells[1, 1].Style.Font.Bold = true;
            ws.Cells[1, 1].Style.Font.Size = 14;
            ws.Cells[2, 1].Value = $"Kỳ: {from:dd/MM/yyyy} — {to:dd/MM/yyyy} · Xuất lúc: {DateTime.UtcNow:dd/MM/yyyy HH:mm} UTC";
            ws.Cells[2, 1].Style.Font.Italic = true;
            ws.Cells[3, 1].Value = "TT 111/2013 (sửa TT 92/2015): chi trả cá nhân ≥ ngưỡng → khấu trừ tại nguồn trước khi chi.";

            var headers = new[]
            {
                "Ngày chi", "Người nhận", "Mã yêu cầu", "Gross (VNĐ)",
                "Thuế suất", "Khấu trừ (VNĐ)", "Net chi (VNĐ)"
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
            foreach (var r in report.Items)
            {
                ws.Cells[row, 1].Value = r.CreatedAt.ToString("dd/MM/yyyy HH:mm");
                ws.Cells[row, 2].Value = r.PayeeName ?? r.PayeeCustomerId.ToString()[..8];
                ws.Cells[row, 3].Value = r.WithdrawalRequestId.ToString();
                ws.Cells[row, 4].Value = (double)r.GrossAmount;
                ws.Cells[row, 5].Value = (double)r.Rate;
                ws.Cells[row, 6].Value = (double)r.WithheldAmount;
                ws.Cells[row, 7].Value = (double)r.NetAmount;
                row++;
            }

            if (row > 6)
            {
                ws.Cells[6, 4, row - 1, 4].Style.Numberformat.Format = "#,##0";
                ws.Cells[6, 5, row - 1, 5].Style.Numberformat.Format = "0.0%";
                ws.Cells[6, 6, row - 1, 7].Style.Numberformat.Format = "#,##0";
            }

            ws.Cells[row + 1, 3].Value = "TỔNG:";
            ws.Cells[row + 1, 3].Style.Font.Bold = true;
            ws.Cells[row + 1, 4].Value = (double)report.TotalGross;
            ws.Cells[row + 1, 6].Value = (double)report.TotalWithheld;
            ws.Cells[row + 1, 7].Value = (double)report.TotalNet;
            ws.Cells[row + 1, 4, row + 1, 7].Style.Numberformat.Format = "#,##0";
            ws.Cells[row + 1, 4, row + 1, 7].Style.Font.Bold = true;

            ws.Cells.AutoFitColumns();
            return package.GetAsByteArray();
        }
    }
}

using Microsoft.AspNetCore.Components;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Components.Pages.Parking
{
    public partial class CameraList : ComponentBase
    {
        private bool isLoading = true;
        private string? errorMessage;
        private List<ParkingCameraDto> cameras = new();
        private List<CameraProviderDto> providers = new();

        protected override async Task OnInitializedAsync()
        {
            try
            {
                var camTask = Api.GetCamerasAsync();
                var provTask = Api.GetProvidersAsync();
                await Task.WhenAll(camTask, provTask);
                cameras = camTask.Result;
                providers = provTask.Result;
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "CameraList load failed");
                errorMessage = "Không tải được danh sách camera. Kiểm tra kết nối Gateway.";
            }
            finally
            {
                isLoading = false;
            }
        }

        private void GoNew() => NavigationManager.NavigateTo("/parking/cameras/new");
        private void GoEdit(Guid id) => NavigationManager.NavigateTo($"/parking/cameras/{id}");

        private static string HealthClass(ParkingCameraDto cam)
        {
            if (!cam.IsEnabled) return "badge-secondary";
            if (cam.LastHealthOk == true) return "badge-success";
            if (cam.LastHealthOk == false) return "badge-danger";
            return "badge-warning"; // chưa test lần nào
        }

        private static string HealthLabel(ParkingCameraDto cam)
        {
            if (!cam.IsEnabled) return "Đã tắt";
            if (cam.LastHealthOk == true) return $"OK{Age(cam)}";
            if (cam.LastHealthOk == false) return string.IsNullOrEmpty(cam.LastErrorCode)
                ? "Lỗi" : $"Lỗi ({cam.LastErrorCode})";
            return "Chưa kiểm tra";
        }

        private static string Age(ParkingCameraDto cam)
        {
            if (cam.LastHealthAt is not { } at) return "";
            var span = DateTime.UtcNow - at;
            return span.TotalMinutes < 1 ? " vừa xong"
                : span.TotalHours < 1 ? $" {(int)span.TotalMinutes}p trước"
                : $" {(int)span.TotalHours}h trước";
        }
    }
}

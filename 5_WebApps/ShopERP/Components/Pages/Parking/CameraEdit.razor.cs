using Microsoft.AspNetCore.Components;
using VanAn.ShopERP.Services;
using static VanAn.UI.Platform.Components.VanASelect;

namespace VanAn.ShopERP.Components.Pages.Parking
{
    public partial class CameraEdit : ComponentBase
    {
        [Parameter] public Guid? Id { get; set; }

        private bool IsEdit => Id.HasValue;
        private bool isLoading = true;
        private bool isSaving;
        private bool isTesting;
        private bool confirmDisable;
        private string? errorMessage;
        private string? successMessage;
        private string? validationMessage;
        private ParkingCameraUpsertDto form = new();
        private List<CameraProviderDto> providers = new();
        private IReadOnlyList<SelectOption> providerOptions = [];
        private CameraTestResultDto? testResult;

        private string ProviderHint => form.ProviderId switch
        {
            "onvif" => "Camera phải bật ONVIF (Profile S). Tapo: tạo Camera Account trong app.",
            "http-snapshot" => "Hikvision: /ISAPI/Streaming/channels/{channel}01/picture. Dahua: /cgi-bin/snapshot.cgi?channel={channel}.",
            _ => "Không nhập mật khẩu vào URL. Nếu camera chỉ hỗ trợ HTTPS self-signed, dùng HTTP trong LAN."
        };

        protected override async Task OnInitializedAsync()
        {
            try
            {
                providers = await Api.GetProvidersAsync();
                providerOptions = providers
                    .Select(p => new SelectOption(p.ProviderId, p.ProviderName))
                    .ToList();

                if (IsEdit)
                {
                    var cam = await Api.GetCameraAsync(Id!.Value);
                    if (cam is null)
                    {
                        errorMessage = "Không tìm thấy camera.";
                        return;
                    }
                    form = new ParkingCameraUpsertDto
                    {
                        GateCode = cam.GateCode,
                        DisplayName = cam.DisplayName,
                        ProviderId = cam.ProviderId,
                        Transport = cam.Transport,
                        Endpoint = cam.Endpoint,
                        SnapshotUrlTemplate = cam.SnapshotUrlTemplate,
                        ChannelId = cam.ChannelId,
                        Username = null, // không hiển thị credential
                        Password = null
                    };
                }
                else if (providerOptions.Count > 0)
                {
                    form.ProviderId = providerOptions[0].Value;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "CameraEdit load failed");
                errorMessage = "Không tải được dữ liệu camera.";
            }
            finally
            {
                isLoading = false;
            }
        }

        private void OnProviderChanged(string value)
        {
            form.ProviderId = value;
            var cap = providers.FirstOrDefault(p => p.ProviderId == value)?.Capabilities;
            if (!string.IsNullOrEmpty(cap?.Transport))
                form.Transport = cap.Transport;
        }

        private bool Validate()
        {
            if (string.IsNullOrWhiteSpace(form.GateCode) || form.GateCode.Length > 32)
            {
                validationMessage = "Mã cổng bắt buộc, tối đa 32 ký tự.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(form.DisplayName) || form.DisplayName.Length > 128)
            {
                validationMessage = "Tên hiển thị bắt buộc, tối đa 128 ký tự.";
                return false;
            }
            if (!Uri.TryCreate(form.Endpoint, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo))
            {
                validationMessage = "Endpoint phải là http(s)://host[:port] và không chứa user:password.";
                return false;
            }
            validationMessage = null;
            return true;
        }

        private async Task SaveAsync()
        {
            if (!Validate()) return;
            isSaving = true;
            errorMessage = successMessage = null;
            try
            {
                if (IsEdit)
                    await Api.UpdateAsync(Id!.Value, form);
                else
                    await Api.CreateAsync(form);
                successMessage = IsEdit ? "Đã lưu camera." : "Đã tạo camera.";
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Save camera failed");
                errorMessage = $"Lưu thất bại: {ex.Message}";
            }
            finally
            {
                isSaving = false;
            }
        }

        private async Task TestAsync()
        {
            isTesting = true;
            testResult = null;
            try
            {
                testResult = await Api.TestAsync(Id!.Value);
            }
            catch (Exception ex)
            {
                testResult = new CameraTestResultDto { ErrorCode = $"Lỗi: {ex.Message}" };
            }
            finally
            {
                isTesting = false;
            }
        }

        private async Task DisableAsync()
        {
            try
            {
                await Api.DisableAsync(Id!.Value);
                successMessage = "Đã tắt camera.";
                confirmDisable = false;
            }
            catch (Exception ex)
            {
                errorMessage = $"Tắt camera thất bại: {ex.Message}";
            }
        }

        private void GoBack() => NavigationManager.NavigateTo("/parking/cameras");
    }
}

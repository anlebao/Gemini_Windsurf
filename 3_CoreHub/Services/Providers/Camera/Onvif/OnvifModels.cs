namespace VanAn.CoreHub.Services.Providers.Camera.Onvif;

/// <summary>Kết quả resolve profile — cache theo cameraId.</summary>
public sealed record OnvifProfile(Uri MediaXAddr, string ProfileToken);

/// <summary>Fault xác thực — thử lại với WS-Security.</summary>
public sealed class OnvifAuthRequiredException : Exception
{
    public OnvifAuthRequiredException() : base("ONVIF endpoint requires WS-Security auth") { }
}

/// <summary>Profile token cũ hết hạn — xoá cache + retry 1 lần.</summary>
public sealed class OnvifInvalidProfileException : Exception
{
    public OnvifInvalidProfileException() : base("ONVIF profile token rejected (InvalidArgVal)") { }
}

/// <summary>SOAP fault khác / HTTP lỗi không phải auth.</summary>
public sealed class OnvifSoapFaultException : Exception
{
    public OnvifSoapFaultException(string fault) : base(fault) { }
}

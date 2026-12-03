namespace VanAn.Core.Tests.Services.Providers;

/// <summary>A2: fixture SOAP response — inline, không cần file IO.</summary>
public static class OnvifFixtureXml
{
    public const string GetCapabilitiesOk = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:tds="http://www.onvif.org/ver10/device/wsdl"
                    xmlns:tt="http://www.onvif.org/ver10/schema">
          <s:Body>
            <tds:GetCapabilitiesResponse>
              <tds:Capabilities>
                <tt:Media><tt:XAddr>http://192.168.1.64/onvif/media_service</tt:XAddr></tt:Media>
              </tds:Capabilities>
            </tds:GetCapabilitiesResponse>
          </s:Body>
        </s:Envelope>
        """;

    public const string GetCapabilitiesNoMedia = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:tds="http://www.onvif.org/ver10/device/wsdl">
          <s:Body>
            <tds:GetCapabilitiesResponse><tds:Capabilities/></tds:GetCapabilitiesResponse>
          </s:Body>
        </s:Envelope>
        """;

    public const string GetProfilesOk = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:trt="http://www.onvif.org/ver10/media/wsdl">
          <s:Body>
            <trt:GetProfilesResponse>
              <trt:Profiles token="Profile_1"><trt:Name>main</trt:Name></trt:Profiles>
            </trt:GetProfilesResponse>
          </s:Body>
        </s:Envelope>
        """;

    public const string GetProfilesEmpty = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:trt="http://www.onvif.org/ver10/media/wsdl">
          <s:Body><trt:GetProfilesResponse/></s:Body>
        </s:Envelope>
        """;

    public const string GetSnapshotUriOk = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:trt="http://www.onvif.org/ver10/media/wsdl"
                    xmlns:tt="http://www.onvif.org/ver10/schema">
          <s:Body>
            <trt:GetSnapshotUriResponse>
              <trt:MediaUri><tt:Uri>http://192.168.1.64/onvif-http/snapshot?auth=abc</tt:Uri></trt:MediaUri>
            </trt:GetSnapshotUriResponse>
          </s:Body>
        </s:Envelope>
        """;

    public const string GetSnapshotUriPublicIp = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:trt="http://www.onvif.org/ver10/media/wsdl"
                    xmlns:tt="http://www.onvif.org/ver10/schema">
          <s:Body>
            <trt:GetSnapshotUriResponse>
              <trt:MediaUri><tt:Uri>http://8.8.8.8/snap.jpg</tt:Uri></trt:MediaUri>
            </trt:GetSnapshotUriResponse>
          </s:Body>
        </s:Envelope>
        """;

    public const string FaultNotAuthorized = """
        <?xml version="1.0"?>
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                    xmlns:ter="http://www.onvif.org/ver10/error">
          <s:Body>
            <s:Fault>
              <s:Code><s:Value>s:Sender</s:Value>
                <s:Subcode><s:Value>ter:NotAuthorized</s:Value></s:Subcode></s:Code>
              <s:Reason><s:Text>NotAuthorized</s:Text></s:Reason>
            </s:Fault>
          </s:Body>
        </s:Envelope>
        """;
}

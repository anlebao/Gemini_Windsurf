using System.Text.Json;
using System.Text.Json.Serialization;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// DOCLIB-D1 T10: DocumentTemplateApiDto round-trip — Gateway serialize enum dạng string
/// (bài học ecb0700a); kiểm cả int flags lẫn tên camelCase. Missing 'scope' (server cũ)
/// → None — không crash, chỉ bị filter hết (contract chấp nhận).
/// </summary>
public class DocumentTemplateDtoTests
{
    private static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private const string BaseJson = """
        {"id":"cccc3333-0000-4000-8000-cccccccccccc","code":"dieu-le-htx","name":"Điều lệ",
         "kind":"DieuLe","version":1,"effectiveFrom":"2026-01-01T00:00:00Z","sector":"Common",
         "parentCode":null,"bodyMarkdown":"x","paramSchemaJson":"[]",
         "isPlatformDefault":true,"isActive":true
        """;

    [Fact]
    public void Scope_StringEnum_Deserializes()
    {
        var dto = JsonSerializer.Deserialize<DocumentTemplateApiDto>(
            BaseJson + ""","scope":"Cooperative"}""", Opts);

        Assert.NotNull(dto);
        Assert.Equal(LegalFormScope.Cooperative, dto!.Scope);
    }

    [Fact]
    public void Scope_IntFlags_Deserializes()
    {
        var dto = JsonSerializer.Deserialize<DocumentTemplateApiDto>(
            BaseJson + ""","scope":32}""", Opts);

        Assert.NotNull(dto);
        Assert.Equal(LegalFormScope.Cooperative, dto!.Scope);
    }

    [Fact]
    public void Scope_CombinedFlags_Deserializes()
    {
        // Mẫu dùng chung nhiều loại hình (vd giấy ủy quyền): Tnhh*|JointStock|DNTN = 15.
        var dto = JsonSerializer.Deserialize<DocumentTemplateApiDto>(
            BaseJson + ""","scope":15}""", Opts);

        Assert.NotNull(dto);
        Assert.True((dto!.Scope & LegalFormScope.JointStock) != 0);
        Assert.True((dto.Scope & LegalFormScope.HouseholdBusiness) == 0);
    }

    [Fact]
    public void Scope_Missing_Defaults_None_NoCrash()
    {
        var dto = JsonSerializer.Deserialize<DocumentTemplateApiDto>(BaseJson + "}", Opts);

        Assert.NotNull(dto);
        Assert.Equal(LegalFormScope.None, dto!.Scope);
    }
}

using FluentAssertions;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Tests.Services;

/// <summary>
/// CRM-0 foundation — domain rules for campaign rewards (master plan D4):
/// PromoCampaign.ConfigureReward, RedemptionRecord.CreateCampaignGrant,
/// PromoCampaignRecipient.AttachVoucher.
/// </summary>
public class CampaignRewardFoundationTests
{
    private static readonly TenantId T = new(Guid.NewGuid());

    private static PromoCampaign NewPendingCampaign()
        => new(T, "title", "msg", null, 3, null);

    // ============ PromoCampaign.ConfigureReward ============

    [Fact]
    public void ConfigureReward_Points_SetsFields()
    {
        var c = NewPendingCampaign();
        c.ConfigureReward("Points", 500, null);
        c.RewardType.Should().Be("Points");
        c.RewardPoints.Should().Be(500);
        c.RewardCatalogItemId.Should().BeNull();
    }

    [Fact]
    public void ConfigureReward_Voucher_SetsFields()
    {
        var c = NewPendingCampaign();
        var itemId = Guid.NewGuid();
        c.ConfigureReward("Voucher", null, itemId);
        c.RewardType.Should().Be("Voucher");
        c.RewardCatalogItemId.Should().Be(itemId);
        c.RewardPoints.Should().BeNull();
    }

    [Fact]
    public void ConfigureReward_Null_ClearsFields()
    {
        var c = NewPendingCampaign();
        c.ConfigureReward("Points", 500, null);
        c.ConfigureReward(null, null, null);
        c.RewardType.Should().BeNull();
        c.RewardPoints.Should().BeNull();
        c.RewardCatalogItemId.Should().BeNull();
    }

    [Theory]
    [InlineData("Points", 0)]
    [InlineData("Points", -5)]
    public void ConfigureReward_Points_RequiresPositive(string type, int points)
    {
        var c = NewPendingCampaign();
        var act = () => c.ConfigureReward(type, points, null);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ConfigureReward_Voucher_RequiresCatalogItem()
    {
        var c = NewPendingCampaign();
        var act = () => c.ConfigureReward("Voucher", null, null);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ConfigureReward_UnknownType_Throws()
    {
        var c = NewPendingCampaign();
        var act = () => c.ConfigureReward("GiftCard", null, null);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ConfigureReward_AfterProcessing_Throws()
    {
        var c = NewPendingCampaign();
        c.MarkProcessing();
        var act = () => c.ConfigureReward("Points", 100, null);
        act.Should().Throw<InvalidOperationException>();
    }

    // ============ RedemptionRecord.CreateCampaignGrant ============

    [Fact]
    public void CreateCampaignGrant_ZeroPoints_Fulfilled_CampaignSource()
    {
        var customerId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var campaignId = Guid.NewGuid();

        var r = RedemptionRecord.CreateCampaignGrant(T, customerId, itemId, campaignId);

        r.PointsSpent.Should().Be(0);
        r.Status.Should().Be("Fulfilled");
        r.Source.Should().Be("Campaign");
        r.PromoCampaignId.Should().Be(campaignId);
        r.CustomerId.Should().Be(customerId);
        r.CatalogItemId.Should().Be(itemId);
        r.FulfilledAt.Should().NotBeNull();
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void CreateCampaignGrant_EmptyGuid_Throws(bool emptyCustomer, bool emptyItem, bool emptyCampaign)
    {
        var act = () => RedemptionRecord.CreateCampaignGrant(
            T,
            emptyCustomer ? Guid.Empty : Guid.NewGuid(),
            emptyItem ? Guid.Empty : Guid.NewGuid(),
            emptyCampaign ? Guid.Empty : Guid.NewGuid());
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void RedemptionRecord_PublicCtor_StillRejectsZeroPoints()
    {
        var act = () => new RedemptionRecord(T, Guid.NewGuid(), Guid.NewGuid(), 0);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void RedemptionRecord_DefaultSource_IsCustomer()
    {
        var r = new RedemptionRecord(T, Guid.NewGuid(), Guid.NewGuid(), 100);
        r.Source.Should().Be("Customer");
        r.PromoCampaignId.Should().BeNull();
    }

    // ============ PromoCampaignRecipient.AttachVoucher ============

    [Fact]
    public void AttachVoucher_SetsVoucherId()
    {
        var r = new PromoCampaignRecipient(T, Guid.NewGuid(), Guid.NewGuid());
        var voucherId = Guid.NewGuid();
        r.AttachVoucher(voucherId);
        r.VoucherId.Should().Be(voucherId);
    }

    [Fact]
    public void AttachVoucher_Empty_Throws()
    {
        var r = new PromoCampaignRecipient(T, Guid.NewGuid(), Guid.NewGuid());
        var act = () => r.AttachVoucher(Guid.Empty);
        act.Should().Throw<ArgumentException>();
    }
}

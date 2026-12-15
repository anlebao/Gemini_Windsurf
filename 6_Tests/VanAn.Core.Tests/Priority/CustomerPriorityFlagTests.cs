using FluentAssertions;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1D TDD — Customer priority opt-in flags (T1–T8).
/// Nullable bool? columns, null = false for legacy rows. Minor protection &lt;16 (D-LEGAL.3).
/// </summary>
public class CustomerPriorityFlagTests
{
    private static Customer NewCustomer()
        => new(new TenantId(Guid.NewGuid()), "Priority Flag Test", "0900000001");

    private static DateTime BirthdayForAge(int years)
        => DateTime.UtcNow.Date.AddYears(-years);

    [Fact(DisplayName = "T1: new Customer defaults PriorityEnabled/PriorityMode/MinorRestricted to null (false-equivalent)")]
    public void T1_NewCustomer_FlagsDefaultNull()
    {
        var customer = NewCustomer();

        customer.PriorityEnabled.Should().BeNull();
        customer.PriorityMode.Should().BeNull();
        customer.MinorRestricted.Should().BeNull();
        (customer.PriorityEnabled == true).Should().BeFalse("null-as-false");
        (customer.PriorityMode == true).Should().BeFalse("null-as-false");
        (customer.MinorRestricted == true).Should().BeFalse("null-as-false");
    }

    [Fact(DisplayName = "T2: EnablePriority sets enabled+mode true and bumps UpdatedAt")]
    public void T2_EnablePriority_SetsBothFlags()
    {
        var customer = NewCustomer();
        var before = customer.UpdatedAt;

        customer.EnablePriority();

        customer.PriorityEnabled.Should().BeTrue();
        customer.PriorityMode.Should().BeTrue();
        customer.UpdatedAt.Should().BeOnOrAfter(before);
    }

    [Fact(DisplayName = "T2b: EnablePriority(modeOn:false) enables program but leaves mode off")]
    public void T2b_EnablePriority_ModeOff()
    {
        var customer = NewCustomer();

        customer.EnablePriority(modeOn: false);

        customer.PriorityEnabled.Should().BeTrue();
        customer.PriorityMode.Should().BeFalse();
    }

    [Fact(DisplayName = "T3: EnablePriority throws when MinorRestricted=true and does not change flags")]
    public void T3_EnablePriority_MinorRestricted_Throws()
    {
        var customer = NewCustomer();
        customer.ApplyMinorRestriction();

        var act = () => customer.EnablePriority();

        act.Should().Throw<InvalidOperationException>();
        customer.PriorityEnabled.Should().BeFalse();
        customer.PriorityMode.Should().BeFalse();
    }

    [Fact(DisplayName = "T4: SetPriorityMode(true) throws when PriorityEnabled is not true")]
    public void T4_SetPriorityModeOn_RequiresEnabled()
    {
        var customer = NewCustomer();

        var act = () => customer.SetPriorityMode(true);

        act.Should().Throw<InvalidOperationException>();
        customer.PriorityMode.Should().BeNull();
    }

    [Fact(DisplayName = "T5: SetPriorityMode(false) is idempotent even when never enabled")]
    public void T5_SetPriorityModeOff_Idempotent()
    {
        var customer = NewCustomer();

        customer.SetPriorityMode(false);
        customer.SetPriorityMode(false);

        customer.PriorityMode.Should().BeFalse();
        customer.PriorityEnabled.Should().BeNull();
    }

    [Fact(DisplayName = "T5b: SetPriorityMode(true) on minor-restricted customer throws")]
    public void T5b_SetPriorityModeOn_MinorRestricted_Throws()
    {
        var customer = NewCustomer();
        customer.EnablePriority();
        customer.SetPriorityMode(false);
        customer.ApplyMinorRestriction();

        var act = () => customer.SetPriorityMode(true);

        act.Should().Throw<InvalidOperationException>();
        customer.PriorityMode.Should().BeFalse();
    }

    [Fact(DisplayName = "T6: DisablePriority sets both flags false")]
    public void T6_DisablePriority_SetsBothFalse()
    {
        var customer = NewCustomer();
        customer.EnablePriority();

        customer.DisablePriority();

        customer.PriorityEnabled.Should().BeFalse();
        customer.PriorityMode.Should().BeFalse();
    }

    [Fact(DisplayName = "T7: SetBirthday under 16 applies minor restriction and forces flags false")]
    public void T7_BirthdayUnder16_AppliesMinorRestriction()
    {
        var customer = NewCustomer();
        customer.EnablePriority(); // flags on first — birthday protection must force them off

        customer.SetBirthday(BirthdayForAge(15));

        customer.MinorRestricted.Should().BeTrue();
        customer.PriorityEnabled.Should().BeFalse();
        customer.PriorityMode.Should().BeFalse();
    }

    [Fact(DisplayName = "T7b: SetBirthday at exactly 16 does NOT apply restriction")]
    public void T7b_BirthdayAt16_NoRestriction()
    {
        var customer = NewCustomer();

        customer.SetBirthday(BirthdayForAge(16));

        customer.MinorRestricted.Should().BeNull();
    }

    [Fact(DisplayName = "T8: birthday >=16 does NOT clear a manually-set MinorRestricted flag")]
    public void T8_BirthdayOver16_DoesNotClearRestriction()
    {
        var customer = NewCustomer();
        customer.ApplyMinorRestriction(); // support/legal manual flag

        customer.SetBirthday(BirthdayForAge(30));

        customer.MinorRestricted.Should().BeTrue();
    }

    [Fact(DisplayName = "T8b: ClearMinorRestriction exists for future internal/support workflows")]
    public void T8b_ClearMinorRestriction_ResetsFlag()
    {
        var customer = NewCustomer();
        customer.ApplyMinorRestriction();

        customer.ClearMinorRestriction();

        customer.MinorRestricted.Should().BeFalse();
    }

    [Theory(DisplayName = "T7c: IsMinorAt boundary — strictly under 16 at evaluation date")]
    [InlineData(15, 11, true)]   // 15y11m → minor
    [InlineData(16, 0, false)]   // exactly 16 → not minor
    [InlineData(10, 0, true)]
    [InlineData(40, 0, false)]
    public void T7c_IsMinorAt_Boundary(int years, int months, bool expected)
    {
        var today = new DateOnly(2026, 12, 15);
        var birthday = today.AddYears(-years).AddMonths(-months);

        Customer.IsMinorAt(birthday, today).Should().Be(expected);
    }

    [Fact(DisplayName = "T7d: IsMinorAt handles not-yet-passed birthday this year")]
    public void T7d_IsMinorAt_BirthdayNotYetPassed()
    {
        var today = new DateOnly(2026, 6, 1);
        // Born 2010-07-01 → turns 16 on 2026-07-01, still 15 on 2026-06-01 → minor
        Customer.IsMinorAt(new DateOnly(2010, 7, 1), today).Should().BeTrue();
        // Same person one month later → 16 → not minor
        Customer.IsMinorAt(new DateOnly(2010, 7, 1), new DateOnly(2026, 8, 1)).Should().BeFalse();
    }
}

using FrontDesk.Api.Domain;

namespace FrontDesk.Api.Tests.Domain;

// The table in docs/ARCHITECTURE.md ("Who holds each permission").
public class PermissionsTests
{
    [Theory]
    [InlineData(Permission.Confirm, true, false, true)]
    [InlineData(Permission.CheckIn, true, false, true)]
    [InlineData(Permission.CheckOut, true, false, true)]
    [InlineData(Permission.Seat, false, true, true)]
    [InlineData(Permission.ReopenCheckout, false, false, true)]
    [InlineData(Permission.EditChecklist, true, false, true)]
    [InlineData(Permission.Book, true, false, true)]
    [InlineData(Permission.Cancel, true, false, true)]
    [InlineData(Permission.NoShow, true, false, true)]
    [InlineData(Permission.Move, true, false, true)]
    [InlineData(Permission.SwitchPractice, false, false, true)]
    [InlineData(Permission.RecordPayment, true, false, true)]
    [InlineData(Permission.ViewDayTotals, false, false, true)]
    [InlineData(Permission.ImportPatients, false, false, true)]
    public void Each_role_holds_exactly_its_permissions(Permission permission, bool frontDesk, bool provider, bool manager)
    {
        Assert.Equal(frontDesk, Permissions.Can(Role.FrontDesk, permission));
        Assert.Equal(provider, Permissions.Can(Role.Provider, permission));
        Assert.Equal(manager, Permissions.Can(Role.OfficeManager, permission));
    }

    [Fact]
    public void Every_permission_is_covered_by_the_test_above()
    {
        var tested = typeof(PermissionsTests).GetMethod(nameof(Each_role_holds_exactly_its_permissions))!
            .GetCustomAttributes(typeof(InlineDataAttribute), false)
            .Cast<InlineDataAttribute>()
            .Select(a => (Permission)a.GetData(null!).First()[0])
            .ToHashSet();
        Assert.Equal(Enum.GetValues<Permission>().ToHashSet(), tested);
    }
}

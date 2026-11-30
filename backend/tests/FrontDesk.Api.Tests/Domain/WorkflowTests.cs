using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;
using static FrontDesk.Api.Domain.AppointmentStatus;

namespace FrontDesk.Api.Tests.Domain;

public class WorkflowTests
{
    private static readonly DateTime Now = Seed.DemoNow; // 9:40

    [Theory]
    [InlineData(Scheduled, Confirmed, Permission.Confirm)]
    [InlineData(Confirmed, Arrived, Permission.CheckIn)]
    [InlineData(Arrived, InChair, Permission.Seat)]
    [InlineData(InChair, Completed, Permission.CheckOut)]
    public void NextAction_walks_the_happy_path(AppointmentStatus from, AppointmentStatus to, Permission permission)
    {
        var next = Workflow.NextAction(from);
        Assert.NotNull(next);
        Assert.Equal(to, next.Status);
        Assert.Equal(permission, next.Permission);
    }

    [Theory]
    [InlineData(Completed)]
    [InlineData(Cancelled)]
    [InlineData(NoShow)]
    public void NextAction_is_null_at_the_end(AppointmentStatus status)
    {
        Assert.Null(Workflow.NextAction(status));
    }

    [Fact]
    public void Reopening_a_checked_out_visit_needs_the_office_manager_permission()
    {
        Assert.Equal(Permission.ReopenCheckout, Workflow.PreviousAction(Completed)!.Permission);
    }

    [Theory]
    [InlineData(Scheduled, true)]
    [InlineData(Confirmed, true)]
    [InlineData(Arrived, false)]
    [InlineData(InChair, false)]
    [InlineData(Completed, false)]
    public void Only_a_visit_that_has_not_started_can_be_cancelled(AppointmentStatus status, bool allowed)
    {
        Assert.Equal(allowed, Workflow.CancelAction(status) is not null);
    }

    [Fact]
    public void NoShow_needs_the_start_time_to_have_passed()
    {
        Assert.NotNull(Workflow.NoShowAction(Confirmed, Seed.At("08:00"), Now));
        Assert.Null(Workflow.NoShowAction(Confirmed, Seed.At("10:00"), Now));
        Assert.Null(Workflow.NoShowAction(Arrived, Seed.At("08:00"), Now));
    }

    [Fact]
    public void MinutesLate_counts_only_expected_visits_past_their_start()
    {
        Assert.Equal(40, Workflow.MinutesLate(Confirmed, Seed.At("09:00"), Now));
        Assert.Null(Workflow.MinutesLate(Arrived, Seed.At("09:00"), Now));
        Assert.Null(Workflow.MinutesLate(Scheduled, Seed.At("10:00"), Now));
    }

    [Theory]
    [InlineData(Confirmed, Arrived, Permission.CheckIn)] // forward
    [InlineData(Arrived, Confirmed, Permission.CheckIn)] // undo
    [InlineData(Completed, InChair, Permission.ReopenCheckout)] // reopen
    [InlineData(Confirmed, Cancelled, Permission.Cancel)] // cancel
    [InlineData(Cancelled, Confirmed, Permission.Cancel)] // restore
    [InlineData(Cancelled, Scheduled, Permission.Cancel)] // restore
    [InlineData(NoShow, Scheduled, Permission.NoShow)] // undo no-show, exact status
    [InlineData(NoShow, Confirmed, Permission.NoShow)]
    public void StatusChange_allows_the_changes_the_board_makes(
        AppointmentStatus from, AppointmentStatus to, Permission permission)
    {
        Assert.Equal(permission, Workflow.StatusChange(from, to, Seed.At("08:00"), Now));
    }

    [Theory]
    [InlineData(Scheduled, Completed)] // skipping steps
    [InlineData(Scheduled, InChair)]
    [InlineData(Arrived, Cancelled)] // too late to cancel
    [InlineData(Completed, Scheduled)]
    [InlineData(Cancelled, Arrived)]
    public void StatusChange_refuses_jumps_the_board_never_makes(AppointmentStatus from, AppointmentStatus to)
    {
        Assert.Null(Workflow.StatusChange(from, to, Seed.At("08:00"), Now));
    }

    [Fact]
    public void StatusChange_refuses_a_no_show_before_the_start_time()
    {
        Assert.Null(Workflow.StatusChange(Confirmed, NoShow, Seed.At("10:00"), Now));
        Assert.Equal(Permission.NoShow, Workflow.StatusChange(Confirmed, NoShow, Seed.At("09:00"), Now));
    }
}

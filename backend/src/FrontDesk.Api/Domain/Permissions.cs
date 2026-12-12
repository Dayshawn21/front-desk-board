namespace FrontDesk.Api.Domain;

public enum Permission
{
    Confirm,
    CheckIn,
    Seat,
    CheckOut,
    ReopenCheckout,
    EditChecklist,
    SwitchPractice,
    Book,
    Cancel,
    NoShow,
    Move,
    RecordPayment,
    ViewDayTotals,
    ImportPatients,
}

// Port of src/lib/permissions.ts. In the React app this table only hides
// buttons; here the server enforces it on every request.
public static class Permissions
{
    private static readonly Role[] Desk = [Role.FrontDesk, Role.OfficeManager];

    private static readonly Dictionary<Permission, Role[]> Rules = new()
    {
        [Permission.Confirm] = Desk,
        [Permission.CheckIn] = Desk,
        [Permission.Seat] = [Role.Provider, Role.OfficeManager],
        [Permission.CheckOut] = Desk,
        [Permission.ReopenCheckout] = [Role.OfficeManager],
        [Permission.EditChecklist] = Desk,
        [Permission.SwitchPractice] = [Role.OfficeManager],
        [Permission.Book] = Desk,
        [Permission.Cancel] = Desk,
        [Permission.NoShow] = Desk,
        [Permission.Move] = Desk, // a visit that hasn't checked in
        [Permission.RecordPayment] = Desk,
        [Permission.ViewDayTotals] = [Role.OfficeManager],
        [Permission.ImportPatients] = [], // nobody until it is built
    };

    // Every permission must have a row; the static check runs once at startup.
    static Permissions()
    {
        var missing = Enum.GetValues<Permission>().Where(p => !Rules.ContainsKey(p)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"No rule for: {string.Join(", ", missing)}");
        }
    }

    public static bool Can(Role role, Permission permission) => Rules[permission].Contains(role);
}

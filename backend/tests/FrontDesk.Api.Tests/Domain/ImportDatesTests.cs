using System.Globalization;
using FrontDesk.Api.Domain;

namespace FrontDesk.Api.Tests.Domain;

// Dates of birth in an old system's export (docs/specs/patient-import.md,
// criteria 5 to 7). A wrong birthday is worse than a row someone has to fix,
// so anything that needs a guess is refused.
public class ImportDatesTests
{
    private static readonly DateOnly Today = new(2026, 11, 17);

    private static string? Read(string value, DateOrder order = DateOrder.MonthFirst) =>
        ImportDates.Read(value, order, Today)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("3/4/1988", "1988-03-04")]
    [InlineData("03/04/1988", "1988-03-04")]
    [InlineData("03-04-1988", "1988-03-04")]
    [InlineData("1988-03-04", "1988-03-04")]
    [InlineData("Mar 4, 1988", "1988-03-04")]
    [InlineData("  3/4/1988  ", "1988-03-04")]
    public void Month_first(string value, string expected) => Assert.Equal(expected, Read(value));

    [Theory]
    [InlineData("3/4/1988", "1988-04-03")]
    [InlineData("03-04-1988", "1988-04-03")]
    [InlineData("25/12/1988", "1988-12-25")]
    [InlineData("1988-03-04", "1988-03-04")] // always year first
    [InlineData("Mar 4, 1988", "1988-03-04")] // the month is a word
    public void Day_first(string value, string expected) => Assert.Equal(expected, Read(value, DateOrder.DayFirst));

    // The file's order is never switched for one row that doesn't fit it.
    [Theory]
    [InlineData("25/12/1988", DateOrder.MonthFirst)]
    [InlineData("12/25/1988", DateOrder.DayFirst)]
    public void A_date_that_only_fits_the_other_order_is_refused(string value, DateOrder order) =>
        Assert.Null(Read(value, order));

    [Theory]
    [InlineData("3/4/88", "1988-03-04")] // 2088 is in the future
    [InlineData("3/4/27", "1927-03-04")] // so is 2027
    [InlineData("3/4/05", "2005-03-04")] // 1905 is over 120 years ago
    [InlineData("11/18/26", "1926-11-18")] // 2026-11-18 is tomorrow
    [InlineData("11/16/06", "2006-11-16")] // 1906-11-16 is a day too old
    public void A_two_digit_year_is_read_when_one_century_fits(string value, string expected) =>
        Assert.Equal(expected, Read(value));

    [Theory]
    [InlineData("3/4/24")] // 1924 or 2024
    [InlineData("11/17/26")] // 1926, or born today
    [InlineData("11/17/06")] // 120 today, or 20 today
    public void A_two_digit_year_is_refused_when_both_centuries_fit(string value) => Assert.Null(Read(value));

    [Theory]
    [InlineData("11/17/2026", "2026-11-17")] // born today
    [InlineData("11/17/1906", "1906-11-17")] // 120 today
    [InlineData("02/29/2024", "2024-02-29")]
    public void The_edges_of_the_range_are_allowed(string value, string expected) => Assert.Equal(expected, Read(value));

    [Theory]
    [InlineData("02/30/1988")] // no such day
    [InlineData("02/29/2023")] // not a leap year
    [InlineData("11/18/2026")] // tomorrow
    [InlineData("11/16/1906")] // over 120
    [InlineData("32205")] // Excel's number for a date
    [InlineData("00/00/0000")]
    [InlineData("3/1988")]
    [InlineData("unknown")]
    public void Anything_else_is_refused(string value) => Assert.Null(Read(value));
}

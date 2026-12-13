using System.Globalization;
using FrontDesk.Api.Domain;

namespace FrontDesk.Api.Tests.Domain;

// Who might be the same person (docs/specs/patient-import.md, criterion 9).
public class PatientMatchingTests
{
    private static ImportPerson Person(string first, string last, string? dob) =>
        new(first, last, dob is null ? null : DateOnly.Parse(dob, CultureInfo.InvariantCulture));

    // Asked both ways round: the answer can't depend on which came first.
    private static void AssertMatch(bool expected, ImportPerson a, ImportPerson b)
    {
        Assert.Equal(expected, PatientMatching.MightBeSamePerson(a, b));
        Assert.Equal(expected, PatientMatching.MightBeSamePerson(b, a));
    }

    [Theory]
    [InlineData("Robert")] // the same record
    [InlineData("Bob")] // a nickname
    [InlineData("Rachel")] // a twin: asked about, not decided
    public void The_same_last_name_and_date_of_birth_might_be(string first) =>
        AssertMatch(true, Person("Robert", "Bell", "1975-08-02"), Person(first, "Bell", "1975-08-02"));

    [Theory]
    [InlineData("1975-08-02", null)]
    [InlineData(null, null)]
    public void The_same_full_name_with_a_date_of_birth_missing_might_be(string? a, string? b) =>
        AssertMatch(true, Person("Robert", "Bell", a), Person("Robert", "Bell", b));

    [Theory]
    [InlineData("tomás", "REYES")]
    [InlineData("Tomas", "Reyes")]
    [InlineData(" Tomás ", "Reyes ")]
    public void Case_accents_and_spaces_do_not_count(string first, string last)
    {
        AssertMatch(true, Person("Tomás", "Reyes", null), Person(first, last, null));
        AssertMatch(true, Person("Tomás", "Reyes", "1979-02-28"), Person(first, last, "1979-02-28"));
    }

    [Theory]
    [InlineData("O'Brien", "OBrien")]
    [InlineData("Smith-Jones", "Smith Jones")]
    [InlineData("De La Cruz", "Delacruz")]
    public void Punctuation_and_inner_spaces_do_not_count(string a, string b) =>
        AssertMatch(true, Person("Ana", a, "1988-03-14"), Person("Ana", b, "1988-03-14"));

    [Fact]
    public void The_same_full_name_with_two_dates_of_birth_is_two_people() =>
        AssertMatch(false, Person("Robert", "Bell", "1975-08-02"), Person("Robert", "Bell", "2001-01-09"));

    [Fact]
    public void The_last_name_alone_is_not_enough()
    {
        AssertMatch(false, Person("Robert", "Bell", null), Person("Rachel", "Bell", null));
        AssertMatch(false, Person("Robert", "Bell", "1975-08-02"), Person("Rachel", "Bell", null));
    }

    [Fact]
    public void The_date_of_birth_alone_is_not_enough() =>
        AssertMatch(false, Person("Robert", "Bell", "1975-08-02"), Person("Robert", "Hart", "1975-08-02"));

    // Keeping only a-z would turn all four of these names into "".
    [Fact]
    public void Names_in_another_alphabet_are_compared_too()
    {
        AssertMatch(false, Person("Анна", "Иванова", null), Person("Ольга", "Петрова", null));
        AssertMatch(true, Person("Анна", "Иванова", null), Person("анна", "ИВАНОВА", null));
    }
}

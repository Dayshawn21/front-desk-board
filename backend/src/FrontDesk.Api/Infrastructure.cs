using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrontDesk.Api;

// Opening hours go over the wire as "08:00", like src/types.ts.
public class ClockTimeConverter : JsonConverter<TimeOnly>
{
    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TimeOnly.Parse(reader.GetString()!, CultureInfo.InvariantCulture);

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("HH:mm", CultureInfo.InvariantCulture));
}

// A clock stopped at one practice wall-clock time, for the demo and tests.
public class FixedTimeProvider(DateTime localNow) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() =>
        new(DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified), TimeSpan.Zero);
}

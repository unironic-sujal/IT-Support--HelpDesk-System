using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HelpDesk.Api.Data;

/// <summary>Makes every DateTimeOffset column store UTC (offset +00:00).</summary>
public static class UtcDateTimeOffsetConvention
{
    private static readonly ValueConverter<DateTimeOffset, DateTimeOffset> RequiredConverter =
        new(value => value.ToUniversalTime(), value => value);

    private static readonly ValueConverter<DateTimeOffset?, DateTimeOffset?> OptionalConverter =
        new(value => value.HasValue ? value.Value.ToUniversalTime() : value, value => value);

    public static void Apply(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset))
                {
                    property.SetValueConverter(RequiredConverter);
                }
                else if (property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetValueConverter(OptionalConverter);
                }
            }
        }
    }
}

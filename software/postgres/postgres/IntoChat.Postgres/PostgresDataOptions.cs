using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace IntoChat.Postgres;

public sealed class PostgresDataOptions
{
    public string? ConnectionString { get; set; }

    [Range(1, 1000)]
    public int MaxPoolSize { get; set; } = 32;

    public bool AutoMigrate { get; set; } = true;
}

[OptionsValidator]
public sealed partial class PostgresDataOptionsValidator : IValidateOptions<PostgresDataOptions>;

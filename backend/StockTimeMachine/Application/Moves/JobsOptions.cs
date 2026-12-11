namespace StockTimeMachine;

// Typed view of the "Jobs" configuration section. Defaults and the
// non-positive fallbacks match the values the runner used when it read raw
// configuration keys directly.
public sealed class JobsOptions
{
    public const string SectionName = "Jobs";
    public const double DefaultTimeoutMinutes = 60;
    public const int DefaultMaxConcurrent = 2;

    public double TimeoutMinutes { get; set; } = DefaultTimeoutMinutes;
    public int MaxConcurrent { get; set; } = DefaultMaxConcurrent;

    public TimeSpan Timeout =>
        TimeSpan.FromMinutes(TimeoutMinutes > 0 ? TimeoutMinutes : DefaultTimeoutMinutes);

    public int EffectiveMaxConcurrent =>
        MaxConcurrent > 0 ? MaxConcurrent : DefaultMaxConcurrent;
}

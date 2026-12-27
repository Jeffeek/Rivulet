using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Rivulet.Core;
using Rivulet.Core.Resilience;

namespace Rivulet.Hosting.Configuration;

/// <summary>
///     Configures ParallelOptionsRivulet from IConfiguration using explicit property setters
///     because ParallelOptionsRivulet uses init-only properties that can't be set normally after construction.
/// </summary>
/// <remarks>
///     Note: This class delegates value assignment to <see cref="ParallelOptionsRivulet.SetConfiguredValue" />
///     so explicitly configured values are preserved for pipeline stage option merging.
/// </remarks>
internal sealed class RivuletOptionsSetup(IConfiguration configuration) : IConfigureOptions<ParallelOptionsRivulet>
{
    private readonly IConfiguration _configuration =
        configuration ?? throw new ArgumentNullException(nameof(configuration));

    public void Configure(ParallelOptionsRivulet options)
    {
        var section = _configuration.GetSection(RivuletHostingConstants.ConfigurationSectionName);
        if (!section.Exists())
            return;

        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.MaxDegreeOfParallelism), int.Parse);
        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.ChannelCapacity), int.Parse);
        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.MaxRetries), int.Parse);
        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.OrderedOutput), bool.Parse);
        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.PerItemTimeout), TimeSpan.Parse);
        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.BaseDelay), TimeSpan.Parse);
        SetPropertyIfExists(options, section, nameof(ParallelOptionsRivulet.ErrorMode), Enum.Parse<ErrorMode>);
        SetPropertyIfExists(options,
            section,
            nameof(ParallelOptionsRivulet.BackoffStrategy),
            Enum.Parse<BackoffStrategy>);
    }

    private static void SetPropertyIfExists<T>(
        ParallelOptionsRivulet options,
        IConfiguration section,
        string propertyName,
        Func<string, T> parser
    )
    {
        var configValue = section[propertyName];
        if (string.IsNullOrEmpty(configValue)) return;

        try
        {
            var value = parser(configValue);
            options.SetConfiguredValue(propertyName, value);
        }
        catch
        {
            // Ignore parsing errors - keep default value
        }
    }
}

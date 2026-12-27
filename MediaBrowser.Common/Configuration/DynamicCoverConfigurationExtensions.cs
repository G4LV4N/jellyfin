using MediaBrowser.Model.Configuration;

namespace MediaBrowser.Common.Configuration;

/// <summary>
/// Extension methods for reading dynamic cover configuration from <see cref="IConfigurationManager"/>.
/// </summary>
public static class DynamicCoverConfigurationExtensions
{
    /// <summary>
    /// Configuration store key for <see cref="DynamicCoverOptions"/> (<c>dynamiccovers.xml</c>).
    /// </summary>
    public const string StoreKey = "dynamiccovers";

    /// <summary>
    /// Gets the current <see cref="DynamicCoverOptions"/>.
    /// </summary>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <returns>The dynamic cover options.</returns>
    public static DynamicCoverOptions GetDynamicCoverOptions(this IConfigurationManager configurationManager)
        => configurationManager.GetConfiguration<DynamicCoverOptions>(StoreKey);
}

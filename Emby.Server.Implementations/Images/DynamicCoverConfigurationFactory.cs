using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Configuration;

namespace Emby.Server.Implementations.Images;

/// <summary>
/// Registers the <c>dynamiccovers.xml</c> named configuration store for Emby-style dynamic covers.
/// </summary>
public sealed class DynamicCoverConfigurationFactory : IConfigurationFactory
{
    /// <inheritdoc />
    public IEnumerable<ConfigurationStore> GetConfigurations()
    {
        return
        [
            new ConfigurationStore
            {
                Key = DynamicCoverConfigurationExtensions.StoreKey,
                ConfigurationType = typeof(DynamicCoverOptions)
            }
        ];
    }
}

using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rivulet.Core;

namespace Rivulet.Hosting;

/// <summary>
///     Extension methods for registering Rivulet services with dependency injection.
/// </summary>
[SuppressMessage("ReSharper", "MemberCanBeInternal")]
public static class ServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        ///     Registers default ParallelOptionsRivulet configuration from IConfiguration.
        /// </summary>
        public IServiceCollection AddRivulet(IConfiguration configuration)
        {
            services.Configure<ParallelOptionsRivulet>(
                configuration.GetSection(RivuletHostingConstants.ConfigurationSectionName));
            return services;
        }

        /// <summary>
        ///     Registers default ParallelOptionsRivulet configuration from an instance.
        ///     Only properties set explicitly on <paramref name="options" /> are applied, so this can be combined with
        ///     <c>AddRivulet(IConfiguration)</c>. The last registration wins.
        /// </summary>
        /// <param name="options">The options to apply.</param>
        public IServiceCollection AddRivulet(ParallelOptionsRivulet options)
        {
            ArgumentNullException.ThrowIfNull(options);

            services.Configure<ParallelOptionsRivulet>(target => target.Apply(options));
            return services;
        }

        /// <summary>
        ///     Registers default ParallelOptionsRivulet configuration with a custom setup action.
        ///     The action cannot change any option, because all properties of ParallelOptionsRivulet are init-only.
        /// </summary>
        [Obsolete("ParallelOptionsRivulet is init-only, so the action cannot change it. Use AddRivulet(new ParallelOptionsRivulet { ... }) instead.")]
        public IServiceCollection AddRivulet(
            Action<ParallelOptionsRivulet> configure
        )
        {
            services.Configure(configure);
            return services;
        }

        /// <summary>
        ///     Registers a named ParallelOptionsRivulet configuration.
        /// </summary>
        public IServiceCollection AddRivulet(
            string name,
            IConfiguration configuration
        )
        {
            services.Configure<ParallelOptionsRivulet>(name,
                configuration.GetSection($"{RivuletHostingConstants.ConfigurationSectionName}:{name}"));
            return services;
        }
    }
}

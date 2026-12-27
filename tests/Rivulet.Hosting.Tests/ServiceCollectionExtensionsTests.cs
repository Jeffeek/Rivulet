using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Rivulet.Core;

namespace Rivulet.Hosting.Tests;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddRivulet_WithConfiguration_ShouldRegisterOptions()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Rivulet:MaxDegreeOfParallelism"] = "4", ["Rivulet:ChannelCapacity"] = "100"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddRivulet(configuration);

        var serviceProvider = services.BuildServiceProvider();
        var options = serviceProvider.GetRequiredService<IOptions<ParallelOptionsRivulet>>();

        options.Value.MaxDegreeOfParallelism.ShouldBe(4);
        options.Value.ChannelCapacity.ShouldBe(100);
    }

    [Fact]
    public void AddRivulet_WithConfigureAction_ShouldRegisterOptions()
    {
        var services = new ServiceCollection();
#pragma warning disable CS0618 // The obsolete overload must keep working
        services.AddRivulet(static _ =>
        {
            // Configuration action is called - we can't test the values directly
            // because MaxDegreeOfParallelism is init-only
        });
#pragma warning restore CS0618

        var serviceProvider = services.BuildServiceProvider();
        var options = serviceProvider.GetRequiredService<IOptions<ParallelOptionsRivulet>>();

        // Just verify the option is registered with defaults
        options.Value.MaxDegreeOfParallelism.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void AddRivulet_WithNamedConfiguration_ShouldRegisterNamedOptions()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Rivulet:Worker1:MaxDegreeOfParallelism"] = "2", ["Rivulet:Worker1:ChannelCapacity"] = "50"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddRivulet("Worker1", configuration);

        var serviceProvider = services.BuildServiceProvider();
        var options = serviceProvider.GetRequiredService<IOptionsSnapshot<ParallelOptionsRivulet>>();

        var workerOptions = options.Get("Worker1");
        workerOptions.MaxDegreeOfParallelism.ShouldBe(2);
        workerOptions.ChannelCapacity.ShouldBe(50);
    }

    [Fact]
    public void AddRivulet_WithConfiguration_ShouldReturnServiceCollection()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        var result = services.AddRivulet(configuration);

        result.ShouldBeSameAs(services);
    }

    [Fact]
    public void AddRivulet_WithConfigureAction_ShouldReturnServiceCollection()
    {
        var services = new ServiceCollection();

#pragma warning disable CS0618 // The obsolete overload must keep working
        var result = services.AddRivulet(static _ => { });
#pragma warning restore CS0618

        result.ShouldBeSameAs(services);
    }

    [Fact]
    public void AddRivulet_WithNamedConfiguration_ShouldReturnServiceCollection()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        var result = services.AddRivulet("TestWorker", configuration);

        result.ShouldBeSameAs(services);
    }

    [Fact]
    public void AddRivulet_WithEmptyConfiguration_ShouldUseDefaults()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddRivulet(configuration);

        var serviceProvider = services.BuildServiceProvider();
        var options = serviceProvider.GetRequiredService<IOptions<ParallelOptionsRivulet>>();

        options.Value.MaxDegreeOfParallelism.ShouldBe(Environment.ProcessorCount);
    }

    [Fact]
    public void AddRivulet_MultipleRegistrations_ShouldAllowChaining()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Rivulet:MaxDegreeOfParallelism"] = "4",
                ["Rivulet:Worker1:MaxDegreeOfParallelism"] = "2",
                ["Rivulet:Worker2:MaxDegreeOfParallelism"] = "6"
            })
            .Build();

        var services = new ServiceCollection();
        services
            .AddRivulet(configuration)
            .AddRivulet("Worker1", configuration)
            .AddRivulet("Worker2", configuration);

        var serviceProvider = services.BuildServiceProvider();
        var defaultOptions = serviceProvider.GetRequiredService<IOptions<ParallelOptionsRivulet>>();
        var namedOptions = serviceProvider.GetRequiredService<IOptionsSnapshot<ParallelOptionsRivulet>>();

        defaultOptions.Value.MaxDegreeOfParallelism.ShouldBe(4);
        namedOptions.Get("Worker1").MaxDegreeOfParallelism.ShouldBe(2);
        namedOptions.Get("Worker2").MaxDegreeOfParallelism.ShouldBe(6);
    }

    // Shows why AddRivulet(Action) cannot configure anything: no property can be assigned in a lambda (CS8852).
    [Fact]
    public void ParallelOptionsRivulet_HasOnlyInitOnlyProperties()
    {
        var setters = typeof(ParallelOptionsRivulet).GetProperties()
            .Select(static p => p.SetMethod)
            .OfType<MethodInfo>()
            .ToList();

        setters.ShouldNotBeEmpty();
        setters.ShouldAllBe(static s => s.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)));
    }

    [Fact]
    public void AddRivulet_WithOptionsInstance_ShouldApplyValuesToEveryOptionsInterface()
    {
        Func<Exception, bool> isTransient = static _ => true;
        var services = new ServiceCollection();

        services.AddRivulet(new ParallelOptionsRivulet { MaxDegreeOfParallelism = 7, MaxRetries = 2, IsTransient = isTransient })
            .ShouldBeSameAs(services);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        ParallelOptionsRivulet[] resolved =
        [
            provider.GetRequiredService<IOptions<ParallelOptionsRivulet>>().Value,
            provider.GetRequiredService<IOptionsMonitor<ParallelOptionsRivulet>>().CurrentValue,
            scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<ParallelOptionsRivulet>>().Value
        ];
        foreach (var options in resolved)
        {
            options.MaxDegreeOfParallelism.ShouldBe(7);
            options.MaxRetries.ShouldBe(2);
            options.IsMaxRetriesSpecified.ShouldBeTrue();
            options.IsTransient.ShouldBeSameAs(isTransient);
        }
    }

    [Fact]
    public void AddRivulet_WithConfigurationAndOptionsInstance_ShouldOverrideOnlySetProperties()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Rivulet:MaxDegreeOfParallelism"] = "4", ["Rivulet:ChannelCapacity"] = "100"
            })
            .Build();

        using var provider = new ServiceCollection()
            .AddRivulet(configuration)
            .AddRivulet(new ParallelOptionsRivulet { MaxDegreeOfParallelism = 7 })
            .BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ParallelOptionsRivulet>>().Value;
        options.MaxDegreeOfParallelism.ShouldBe(7);
        options.ChannelCapacity.ShouldBe(100);
    }

    [Fact]
    public void AddRivulet_WithNullOptionsInstance_ShouldThrow() =>
        Should.Throw<ArgumentNullException>(static () => new ServiceCollection().AddRivulet((ParallelOptionsRivulet)null!));
}

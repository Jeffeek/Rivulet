using Rivulet.Core.Resilience;

namespace Rivulet.Core.Tests;

public sealed class OptionsMergeTests
{
    [Fact]
    public void MergeWith_InheritsUnsetPropertiesFromDefaults()
    {
        var defaults = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 8,
            MaxRetries = 3,
            IsTransient = static ex => ex is InvalidOperationException,
            ErrorMode = ErrorMode.CollectAndContinue
        };
        var overrides = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 2 };

        var merged = defaults.MergeWith(overrides);

        merged.MaxDegreeOfParallelism.ShouldBe(2);
        merged.MaxRetries.ShouldBe(3);
        merged.IsTransient.ShouldBeSameAs(defaults.IsTransient);
        merged.ErrorMode.ShouldBe(ErrorMode.CollectAndContinue);
    }

    [Fact]
    public void MergeWith_ExplicitOverrideWinsOverDefault()
    {
        var defaults = new ParallelOptionsRivulet
        {
            MaxRetries = 3,
            BackoffStrategy = BackoffStrategy.ExponentialJitter,
            ErrorMode = ErrorMode.BestEffort
        };
        var overrides = new ParallelOptionsRivulet
        {
            MaxRetries = 0,
            ErrorMode = ErrorMode.FailFast
        };

        var merged = defaults.MergeWith(overrides);

        merged.MaxRetries.ShouldBe(0);
        merged.ErrorMode.ShouldBe(ErrorMode.FailFast);
        merged.BackoffStrategy.ShouldBe(BackoffStrategy.ExponentialJitter);
    }

    [Fact]
    public void MergeWith_ExplicitNullClearsDefault()
    {
        var defaults = new ParallelOptionsRivulet
        {
            PerItemTimeout = TimeSpan.FromSeconds(30),
            RateLimit = new() { TokensPerSecond = 10, BurstCapacity = 10 },
            OnRetryAsync = static (_, _, _) => ValueTask.CompletedTask
        };
        var overrides = new ParallelOptionsRivulet
        {
            PerItemTimeout = null,
            RateLimit = null,
            OnRetryAsync = null
        };

        var merged = defaults.MergeWith(overrides);

        merged.PerItemTimeout.ShouldBeNull();
        merged.RateLimit.ShouldBeNull();
        merged.OnRetryAsync.ShouldBeNull();
    }

    [Fact]
    public void MergeWith_DoesNotMutateDefaultsOrOverrides()
    {
        var defaults = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 8,
            RateLimit = new() { TokensPerSecond = 10, BurstCapacity = 10 }
        };
        var overrides = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 2 };

        var merged = defaults.MergeWith(overrides);

        merged.MaxDegreeOfParallelism.ShouldBe(2);
        defaults.MaxDegreeOfParallelism.ShouldBe(8);
        overrides.MaxDegreeOfParallelism.ShouldBe(2);
        merged.RateLimit.ShouldNotBeSameAs(defaults.RateLimit);
        merged.RateLimit!.TokensPerSecond.ShouldBe(10);
    }

    [Fact]
    public void CopyConstructor_PreservesSpecifiedProperties()
    {
        var original = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 6, MaxRetries = 2 };
        var copy = new ParallelOptionsRivulet(original) { MaxDegreeOfParallelism = 3 };

        var merged = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 1, MaxRetries = 9, BaseDelay = TimeSpan.FromSeconds(2) }
            .MergeWith(copy);

        merged.MaxDegreeOfParallelism.ShouldBe(3);
        merged.MaxRetries.ShouldBe(2);
        merged.BaseDelay.ShouldBe(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void RetryDelayProvider_IsKeptByCopyAndMerge()
    {
        Func<Exception, TimeSpan?> provider = static _ => TimeSpan.Zero;
        var options = new ParallelOptionsRivulet { RetryDelayProvider = provider };

        new ParallelOptionsRivulet(options).RetryDelayProvider.ShouldBeSameAs(provider);
        new ParallelOptionsRivulet().MergeWith(options).RetryDelayProvider.ShouldBeSameAs(provider);
        options.MergeWith(new()).RetryDelayProvider.ShouldBeSameAs(provider);
    }

    [Fact]
    public void SetConfiguredValue_MarksPropertyAsSpecified()
    {
        var defaults = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 8,
            MaxRetries = 2
        };
        var fromConfiguration = new ParallelOptionsRivulet();
        fromConfiguration.SetConfiguredValue(nameof(ParallelOptionsRivulet.MaxDegreeOfParallelism), 4);

        var merged = defaults.MergeWith(fromConfiguration);

        merged.MaxDegreeOfParallelism.ShouldBe(4);
        merged.MaxRetries.ShouldBe(2);
    }
}

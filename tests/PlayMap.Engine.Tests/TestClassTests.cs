using System.Reflection;

namespace PlayMap.Engine.Tests;

/// <summary>What the test runner does with a test class.</summary>
public sealed class TestClassTests
{
    /// <summary>xunit 2 lets go of a class through IDisposable or IAsyncLifetime and never asks for IAsyncDisposable: a class with that one
    /// alone leaves its folders, and whatever it runs, behind.</summary>
    [Fact]
    public void AClassWithSomethingToLetGoOfIsOneTheRunnerLetsGoOf()
    {
        var kept = typeof(TestClassTests).Assembly.GetTypes()
            .Where(t => t.GetMethods().Any(m => m.GetCustomAttributes<FactAttribute>().Any()))
            .Where(t => t.IsAssignableTo(typeof(IAsyncDisposable)) && !t.IsAssignableTo(typeof(IAsyncLifetime)) && !t.IsAssignableTo(typeof(IDisposable)))
            .Select(t => t.FullName);
        Assert.Empty(kept);
    }
}

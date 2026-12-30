namespace Unilyze.Tests.Runners;

public sealed class StatuslineCacheDecisionTests
{
    [Theory]
    [InlineData(false, null, 60, StatuslineCacheAction.RefreshOnly)]
    [InlineData(true, 10, 60, StatuslineCacheAction.ServeFresh)]
    [InlineData(true, 120, 60, StatuslineCacheAction.ServeStaleAndRefresh)]
    [InlineData(true, 60, 60, StatuslineCacheAction.ServeStaleAndRefresh)] // an age equal to the TTL is stale
    [InlineData(true, 0, 0, StatuslineCacheAction.ServeStaleAndRefresh)] // a zero TTL always refreshes
    [InlineData(true, null, 60, StatuslineCacheAction.ServeStaleAndRefresh)] // an unknown age is stale
    internal void Decide_ReturnsAction(
        bool cacheExists, int? cacheAgeSeconds, int refreshSeconds, StatuslineCacheAction expected)
    {
        Assert.Equal(expected, StatuslineCacheDecision.Decide(cacheExists, cacheAgeSeconds, refreshSeconds));
    }
}

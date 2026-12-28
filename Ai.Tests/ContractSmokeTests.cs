namespace Gp200.Ai.Tests;

public sealed class ContractSmokeTests
{
    [Fact]
    public void Fixtures_are_reachable() => Assert.True(Contract.Load("songs.json").GetArrayLength() > 0);
}

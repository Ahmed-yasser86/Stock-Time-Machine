using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// ARCH-008: vector-store consumers depend on the narrow port they use, not the
// composite. Pure structural guard (no behavior change) alongside HypeTests.
public class InterfaceSegregationTests
{
    private static Type[] ConstructorParameters(Type type) =>
        Assert.Single(type.GetConstructors()).GetParameters().Select(p => p.ParameterType).ToArray();

    [Fact]
    public void ResemblanceService_DependsOnReaderPortOnly()
    {
        var parameters = ConstructorParameters(typeof(HypeResemblanceService));

        Assert.Contains(typeof(IVectorReader), parameters);
        Assert.DoesNotContain(typeof(IVectorStore), parameters);
    }

    [Fact]
    public void CaseIndexer_DependsOnWriterPortOnly()
    {
        var parameters = ConstructorParameters(typeof(HypeCaseIndexer));

        Assert.Contains(typeof(IVectorWriter), parameters);
        Assert.DoesNotContain(typeof(IVectorStore), parameters);
    }
}

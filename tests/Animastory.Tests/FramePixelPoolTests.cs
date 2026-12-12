using Animastory;

namespace Animastory.Tests;

public sealed class FramePixelPoolTests
{
    [Fact]
    public void ReusesOnlyExactSizeAndObeysCountAndByteLimits()
    {
        var pool = new FramePixelPool(maxArrays: 2, maxBytes: 10);
        var first = pool.Rent(4);
        var second = pool.Rent(6);
        var tooLarge = pool.Rent(7);
        pool.Return(first);
        pool.Return(second);
        pool.Return(tooLarge);
        Assert.Same(first, pool.Rent(4));
        Assert.Same(second, pool.Rent(6));
        Assert.NotSame(tooLarge, pool.Rent(7));
        var differentSize = pool.Rent(5);
        pool.Return(differentSize);
        Assert.NotSame(differentSize, pool.Rent(4));
    }

    [Fact]
    public void SimultaneousRentersNeverReceiveTheSameArray()
    {
        var pool = new FramePixelPool(maxArrays: 1, maxBytes: 8);
        var first = pool.Rent(8);
        pool.Return(first);
        var rented = pool.Rent(8);
        Assert.Same(first, rented);
        Assert.NotSame(rented, pool.Rent(8));
    }
}

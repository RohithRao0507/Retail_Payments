using TransactionsIngest.App.Services;

namespace TransactionsIngest.Tests;

public class CardHasherTests
{
    [Theory]
    [InlineData("4111111111111111", "1111")]
    [InlineData("123", "123")]          // shorter than 4
    [InlineData("1234", "1234")]        // exactly 4
    [InlineData("12345", "2345")]       // 5 digits
    public void Last4_ReturnsCorrectSuffix(string card, string expected)
    {
        Assert.Equal(expected, CardHasher.Last4(card));
    }

    [Fact]
    public void Hash_ProducesSha256HexString()
    {
        var hash = CardHasher.Hash("4111111111111111");
        Assert.Equal(64, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);
    }

    [Fact]
    public void Hash_IsDeterministic()
    {
        var h1 = CardHasher.Hash("4111111111111111");
        var h2 = CardHasher.Hash("4111111111111111");
        Assert.Equal(h1, h2);
    }

    [Fact]
    public void Hash_DifferentInputProducesDifferentHash()
    {
        var h1 = CardHasher.Hash("4111111111111111");
        var h2 = CardHasher.Hash("4000000000000002");
        Assert.NotEqual(h1, h2);
    }

    [Fact]
    public void Hash_DoesNotContainRawCardNumber()
    {
        var hash = CardHasher.Hash("4111111111111111");
        Assert.DoesNotContain("4111111111111111", hash);
    }
}

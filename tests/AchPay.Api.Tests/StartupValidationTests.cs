using AchPay.Abstractions.Exceptions;

namespace AchPay.Api.Tests;

public sealed class StartupValidationTests
{
    [Fact]
    public void InvalidKeyRingConfiguration_FailsFastOnStartup()
    {
        using AchPayWebApplicationFactory factory = AchPayWebApplicationFactory.WithOverrides(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Encryption:ActiveKeyVersion"] = "v1",
            ["Encryption:Keys"] = ""
        });

        Assert.Throws<AeadEncryptionException>(() => _ = factory.CreateClient());
    }
}

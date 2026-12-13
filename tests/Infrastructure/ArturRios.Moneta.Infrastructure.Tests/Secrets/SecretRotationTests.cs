using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Util.Test.Attributes;
using Moq;

namespace ArturRios.Moneta.Infrastructure.Tests.Secrets;

public class SecretRotationTests
{
    private static readonly CancellationToken s_token = CancellationToken.None;

    [UnitFact]
    public async Task GivenNoStoredSecretSet_WhenRotated_ThenNothingIsReEncryptedAndNothingRemains()
    {
        // Arrange
        var rotation = new SecretRotation([], Mock.Of<ISecretProtector>());

        // Act
        var report = await rotation.RunAsync(s_token);

        // Assert
        Assert.Equal(new SecretRotationReport(0, 0), report);
    }

    [UnitFact]
    public async Task GivenSeveralStoredSecretSets_WhenRotated_ThenEachIsRotatedAndTheCountsAdd()
    {
        // Arrange
        var protector = Mock.Of<ISecretProtector>();
        var first = new Mock<IStoredSecretSet>();
        first.Setup(set => set.RotateAsync(protector, s_token)).ReturnsAsync(new SecretRotationReport(3, 0));
        var second = new Mock<IStoredSecretSet>();
        second.Setup(set => set.RotateAsync(protector, s_token)).ReturnsAsync(new SecretRotationReport(2, 1));
        var rotation = new SecretRotation([first.Object, second.Object], protector);

        // Act
        var report = await rotation.RunAsync(s_token);

        // Assert
        Assert.Equal(new SecretRotationReport(5, 1), report);
    }
}

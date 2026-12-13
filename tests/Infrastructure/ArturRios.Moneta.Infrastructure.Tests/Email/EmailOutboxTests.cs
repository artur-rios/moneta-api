using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Email;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Infrastructure.Tests.Email;

public class EmailOutboxTests
{
    private static readonly EmailMessage s_message =
        new("ada@example.com", "You're invited", "Open https://moneta.test/invitations/secret-token", "seller@example.com");

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IHermesClient> _hermes = new();
    private readonly AesGcmSecretProtector _protector = new(TestSettings.Read(TestSettings.Valid()).Secrets);
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EmailOutbox Outbox() =>
        new(_hermes.Object, _protector, _emails, _clock, new RecordingLogger<EmailOutbox>());

    private void HermesAnswers(EmailDeliveryOutcome outcome, TimeSpan? retryAfter = null) =>
        _hermes.Setup(hermes => hermes.SendEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailDelivery(outcome, 200, retryAfter));

    private async Task<OutgoingEmail> QueuedAsync()
    {
        var email = Outbox().Queue(s_message);
        await _emails.CreateAsync(email, Token);

        return email;
    }

    [UnitFact]
    public void GivenAMessage_WhenQueued_ThenItsContentIsEncryptedAndItIsLeasedToTheCaller()
    {
        // When
        var email = Outbox().Queue(s_message);

        // Then
        Assert.Equal("ada@example.com", email.To);
        Assert.Equal("seller@example.com", email.ReplyTo);
        Assert.Equal(OutgoingEmailState.Pending, email.State);
        Assert.DoesNotContain("secret-token", email.ProtectedContent);
        Assert.True(_protector.IsCurrent(email.ProtectedContent));
        Assert.Equal(_clock.GetUtcNow(), email.CreatedAt);
        Assert.Equal(_clock.GetUtcNow() + IEmailOutbox.LeaseLength, email.NextAttemptAt);
    }

    [UnitFact]
    public async Task GivenHermesAccepting_WhenSent_ThenTheMessageIsHandedOverAndTheEmailIsSent()
    {
        // Given
        HermesAnswers(EmailDeliveryOutcome.Accepted);
        var email = await QueuedAsync();

        // When
        await Outbox().TrySendAsync(email, Token);

        // Then
        _hermes.Verify(hermes => hermes.SendEmailAsync(s_message, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(OutgoingEmailState.Sent, email.State);
        Assert.Equal(string.Empty, email.ProtectedContent);
        Assert.Equal(OutgoingEmailState.Sent, (await _emails.GetByIdAsync(email.Id, Token)).Data!.State);
    }

    [UnitFact]
    public async Task GivenHermesAskingToWait_WhenSent_ThenTheEmailWaitsForItsNextAttempt()
    {
        // Given
        HermesAnswers(EmailDeliveryOutcome.RetryLater, TimeSpan.FromMinutes(3));
        var email = await QueuedAsync();

        // When
        await Outbox().TrySendAsync(email, Token);

        // Then
        Assert.Equal(OutgoingEmailState.Pending, email.State);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(3), email.NextAttemptAt);
        Assert.NotEqual(string.Empty, email.ProtectedContent);
    }

    [UnitFact]
    public async Task GivenHermesRefusing_WhenSent_ThenTheEmailIsGivenUp()
    {
        // Given
        HermesAnswers(EmailDeliveryOutcome.Refused);
        var email = await QueuedAsync();

        // When
        await Outbox().TrySendAsync(email, Token);

        // Then
        Assert.Equal(OutgoingEmailState.GivenUp, email.State);
    }

    [UnitFact]
    public async Task GivenContentNoKeyReads_WhenSent_ThenTheEmailIsGivenUpWithoutCallingHermes()
    {
        // Given
        var email = await QueuedAsync();
        email.ProtectedContent = "v9:unreadable";

        // When
        await Outbox().TrySendAsync(email, Token);

        // Then
        _hermes.VerifyNoOtherCalls();
        Assert.Equal(OutgoingEmailState.GivenUp, email.State);
    }

    [UnitFact]
    public async Task GivenAnEmailNoLongerPending_WhenSent_ThenHermesIsNotCalled()
    {
        // Given
        HermesAnswers(EmailDeliveryOutcome.Accepted);
        var email = await QueuedAsync();
        await Outbox().TrySendAsync(email, Token);

        // When
        await Outbox().TrySendAsync(email, Token);

        // Then
        _hermes.Verify(hermes => hermes.SendEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}

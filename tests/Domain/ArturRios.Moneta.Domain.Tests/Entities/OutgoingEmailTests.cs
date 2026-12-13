using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class OutgoingEmailTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static OutgoingEmail Pending() => OutgoingEmail.Create("ada@example.com", null, "v1:sealed", s_now);

    [UnitFact]
    public void GivenANewEmail_WhenCreated_ThenItIsPendingAndDueAtOnce()
    {
        // Given / When
        var email = Pending();

        // Then
        Assert.Equal(OutgoingEmailState.Pending, email.State);
        Assert.Equal(0, email.Attempts);
        Assert.Equal(s_now, email.NextAttemptAt);
        Assert.Equal("v1:sealed", email.ProtectedContent);
    }

    [UnitFact]
    public void GivenAPendingEmail_WhenSent_ThenItIsSentAndItsContentIsCleared()
    {
        // Given
        var email = Pending();

        // When
        email.MarkSent(s_now.AddSeconds(1));

        // Then
        Assert.Equal(OutgoingEmailState.Sent, email.State);
        Assert.Equal(s_now.AddSeconds(1), email.SentAt);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(string.Empty, email.ProtectedContent);
    }

    [UnitTheory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    [InlineData(9, 60)]
    public void GivenAFailedAttempt_WhenDeferred_ThenTheNextAttemptBacksOff(int attempts, int minutes)
    {
        // Given
        var email = Pending();
        var at = s_now;

        // When
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            at = at.AddSeconds(1);
            email.Defer(at, null);
        }

        // Then
        Assert.Equal(OutgoingEmailState.Pending, email.State);
        Assert.Equal(attempts, email.Attempts);
        Assert.Equal(at.AddMinutes(minutes), email.NextAttemptAt);
    }

    [UnitFact]
    public void GivenARetryAfterLongerThanTheBackoff_WhenDeferred_ThenItIsHonoured()
    {
        // Given
        var email = Pending();

        // When
        email.Defer(s_now, TimeSpan.FromMinutes(10));

        // Then
        Assert.Equal(s_now.AddMinutes(10), email.NextAttemptAt);
    }

    [UnitFact]
    public void GivenAnEmailPendingForSevenDays_WhenDeferred_ThenItIsGivenUpAndItsContentCleared()
    {
        // Given
        var email = Pending();

        // When
        email.Defer(s_now.AddDays(7), null);

        // Then
        Assert.Equal(OutgoingEmailState.GivenUp, email.State);
        Assert.Equal(string.Empty, email.ProtectedContent);
    }

    [UnitFact]
    public void GivenAnEmailHermesRefused_WhenGivenUp_ThenItIsGivenUpAndItsContentCleared()
    {
        // Given
        var email = Pending();

        // When
        email.GiveUp(s_now);

        // Then
        Assert.Equal(OutgoingEmailState.GivenUp, email.State);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(string.Empty, email.ProtectedContent);
    }

    [UnitFact]
    public void GivenAPendingEmail_WhenLeased_ThenItsNextAttemptWaitsForTheLease()
    {
        // Given
        var email = Pending();

        // When
        email.Lease(s_now.AddMinutes(5));

        // Then
        Assert.Equal(s_now.AddMinutes(5), email.NextAttemptAt);
        Assert.Equal(OutgoingEmailState.Pending, email.State);
        Assert.Equal(0, email.Attempts);
    }
}

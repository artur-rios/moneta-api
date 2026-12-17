using System.Reflection;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Http;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Shared.Tests.Messages;

public class UserFacingMessagesTests
{
    [UnitFact]
    public void GivenEveryApiMessage_WhenRead_ThenNoneNamesHeimdall()
    {
        // Given (every answer the API gives its callers is one of these constants)
        var messages = typeof(AuthMessages).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(AuthMessages).Namespace)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string))
            .Select(field => $"{field.DeclaringType!.Name}.{field.Name}: {field.GetRawConstantValue()}")
            .ToList();

        // When
        var naming = messages.Where(message => message.Split(": ", 2)[1].Contains("Heimdall")).ToList();

        // Then (the person uses Moneta; Heimdall stays behind it)
        Assert.NotEmpty(messages);
        Assert.Empty(naming);
    }

    [UnitFact]
    public void GivenAccountCreationUnavailable_WhenMapped_ThenItIs503()
    {
        Assert.Equal(HttpStatusCodes.ServiceUnavailable,
            InvitationAccountMessageMap.StatusCodes[InvitationAccountMessages.Unavailable]);
    }
}

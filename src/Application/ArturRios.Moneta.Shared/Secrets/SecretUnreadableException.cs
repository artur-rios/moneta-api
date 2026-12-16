namespace ArturRios.Moneta.Shared.Secrets;

/// <summary>
///     A stored secret cannot be decrypted. The message never holds the value, encrypted or not.
/// </summary>
public sealed class SecretUnreadableException(string reason) : Exception($"A stored secret cannot be read: {reason}.");

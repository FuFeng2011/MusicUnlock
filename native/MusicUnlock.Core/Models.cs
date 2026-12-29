namespace MusicUnlock.Core;

/// <summary>Expected, user-presentable decryption failure.</summary>
public class MusicUnlockException : Exception
{
    public MusicUnlockException(string message) : base(message) { }
}

public sealed class QQKeyMissingException : MusicUnlockException
{
    public QQKeyMissingException(string message) : base(message) { }
}

public sealed class FooterParseException : MusicUnlockException
{
    public FooterParseException(string message) : base(message) { }
}

public sealed record NcmMeta(string Title, string Artist);

public sealed record DecryptResult(byte[] Audio, string Extension, NcmMeta? Meta, byte[]? Cover);

public sealed record DecryptOptions(string? KugouDbPath = null, string? QqDbPath = null, string? QqEkey = null);

public sealed record ConversionResult(string OutPath, string Extension, string Name, string? Cover, string Kind);

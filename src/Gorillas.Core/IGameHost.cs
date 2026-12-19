namespace Gorillas.Core;

/// <summary>
/// One INKEY$ result: either a plain character key or an extended key
/// (QBasic's Chr(0) + scan code pair, used for arrows and Delete).
/// </summary>
public readonly struct QbKey
{
    public const byte ScanUp = 72;
    public const byte ScanLeft = 75;
    public const byte ScanRight = 77;
    public const byte ScanDown = 80;
    public const byte ScanDelete = 83;

    public QbKey(char ch, byte scan = 0)
    {
        Char = ch;
        Scan = scan;
    }

    public char Char { get; }
    public byte Scan { get; }

    public static QbKey None => default;
    public static QbKey Extended(byte scan) => new('\0', scan);

    public bool IsExtended => Char == '\0' && Scan != 0;

    /// <summary>True for a character key, comparing letters case-insensitively.</summary>
    public bool Is(char ch) => !IsExtended && char.ToUpperInvariant(Char) == char.ToUpperInvariant(ch);

    public bool IsScan(byte scan) => IsExtended && Scan == scan;
    public bool IsEnter => !IsExtended && Char == '\r';
    public bool IsTab => !IsExtended && Char == '\t';
    public bool IsEscape => !IsExtended && Char == '\x1b';
    public bool IsBackspace => !IsExtended && Char == '\b';
    public bool IsDelete => IsScan(ScanDelete);

    public override string ToString() => IsExtended ? $"Ext{Scan}" : $"'{Char}'";
}

/// <summary>
/// The services the original program got from the interpreter: waiting, the keyboard
/// buffer and a steady animation tick. All members must be awaited on the UI thread.
/// </summary>
public interface IGameHost
{
    /// <summary>Cancelled when the host is shutting down.</summary>
    CancellationToken CancellationToken { get; }

    /// <summary>Rest: pause for roughly the given number of seconds.</summary>
    Task DelayAsync(double seconds);

    /// <summary>Waits for the next animation step (about 20 ms, like Rest .02).</summary>
    Task WaitTickAsync();

    /// <summary>INKEY$ without waiting; null when the buffer is empty.</summary>
    QbKey? PollKey();

    /// <summary>WHILE INKEY$ <> "": WEND</summary>
    void FlushKeys();

    /// <summary>Waits until a key is available.</summary>
    Task<QbKey> WaitKeyAsync();

    /// <summary>Waits for a key or the timeout, whichever comes first.</summary>
    Task<QbKey?> WaitKeyAsync(double timeoutSeconds);
}

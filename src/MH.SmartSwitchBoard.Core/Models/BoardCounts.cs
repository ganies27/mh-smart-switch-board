namespace MH.SmartSwitchBoard.Core;

/// <summary>
/// How many devices a switch board carries. These are the numbers typed in the pop-up
/// and stored in the family's shared instance parameters.
/// </summary>
public sealed class BoardCounts
{
    /// <summary>Amp ratings the family supports (6 A, 16 A, 20 A).</summary>
    public static readonly int[] Ratings = { 6, 16, 20 };

    /// <summary>"1 switch = 1 module"</summary>
    public const int ModulesPerSwitch = 1;

    /// <summary>"1 socket = 2 modules"</summary>
    public const int ModulesPerSocket = 2;

    public int Switch6 { get; set; }
    public int Switch16 { get; set; }
    public int Switch20 { get; set; }

    public int Socket6 { get; set; }
    public int Socket16 { get; set; }
    public int Socket20 { get; set; }

    /// <summary>Fan/dimmer regulators that occupy 1 module (family parameter "1M Regulator").</summary>
    public int Regulator1M { get; set; }

    /// <summary>Regulators that occupy 2 modules (family parameter "2M Regulator").</summary>
    public int Regulator2M { get; set; }

    public int GetSwitches(int rating) => rating switch
    {
        6 => Switch6,
        16 => Switch16,
        20 => Switch20,
        _ => throw new ArgumentOutOfRangeException(nameof(rating), rating, "Unsupported rating")
    };

    public int GetSockets(int rating) => rating switch
    {
        6 => Socket6,
        16 => Socket16,
        20 => Socket20,
        _ => throw new ArgumentOutOfRangeException(nameof(rating), rating, "Unsupported rating")
    };

    public void SetSwitches(int rating, int value)
    {
        switch (rating)
        {
            case 6: Switch6 = value; break;
            case 16: Switch16 = value; break;
            case 20: Switch20 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(rating), rating, "Unsupported rating");
        }
    }

    public void SetSockets(int rating, int value)
    {
        switch (rating)
        {
            case 6: Socket6 = value; break;
            case 16: Socket16 = value; break;
            case 20: Socket20 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(rating), rating, "Unsupported rating");
        }
    }

    public int TotalSwitches => Switch6 + Switch16 + Switch20;
    public int TotalSockets => Socket6 + Socket16 + Socket20;
    public int TotalRegulators => Regulator1M + Regulator2M;

    /// <summary>True when nothing has been entered at all.</summary>
    public bool IsEmpty => TotalSwitches == 0 && TotalSockets == 0 && TotalRegulators == 0;

    public BoardCounts Clone() => (BoardCounts)MemberwiseClone();
}

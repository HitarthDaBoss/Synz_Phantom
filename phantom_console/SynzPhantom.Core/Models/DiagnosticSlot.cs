namespace SynzPhantom.Core.Models;

/// <summary>
/// Represents a single slot in the 16-dim binary diagnostic vector.
/// Indices 0-7 are protocol types, indices 8-15 are exploit/anomaly categories.
/// Maps directly to the PhantomQHead label encoding in DEVLOG.md.
/// </summary>
public record DiagnosticSlot(int Index, string Name, string Category, float Probability, bool IsActive);

/// <summary>
/// Static registry of all 16 diagnostic slot definitions.
/// Matches the label encoding table from the QGAN Factory.
/// </summary>
public static class SlotDefinitions
{
    public static readonly (string Name, string Category)[] All =
    [
        // Protocol slots (0-7)
        ("TCP",            "Protocol"),
        ("UDP",            "Protocol"),
        ("ICMP",           "Protocol"),
        ("DNS",            "Protocol"),
        ("HTTP",           "Protocol"),
        ("HTTPS",          "Protocol"),
        ("SSH",            "Protocol"),
        ("Modbus",         "Protocol"),
        // Exploit/anomaly slots (8-15)
        ("BufferOverflow", "Exploit"),
        ("SQLi",           "Exploit"),
        ("DMA Attack",     "Exploit"),
        ("MemoryLeak",     "Exploit"),
        ("ROP Chain",      "Exploit"),
        ("PrivEsc",        "Exploit"),
        ("DoS/DDoS",       "Exploit"),
        ("PortScan",       "Exploit"),
    ];

    public const int SlotCount = 16;
    public const float ActivationThreshold = 0.5f;

    /// <summary>
    /// Decode raw logits into an array of DiagnosticSlot records.
    /// Applies sigmoid then thresholds at 0.5.
    /// </summary>
    public static DiagnosticSlot[] Decode(float[] logits)
    {
        if (logits.Length != SlotCount)
            throw new ArgumentException($"Expected {SlotCount} logits, got {logits.Length}");

        var slots = new DiagnosticSlot[SlotCount];
        for (int i = 0; i < SlotCount; i++)
        {
            float probability = Sigmoid(logits[i]);
            bool active = probability > ActivationThreshold;
            slots[i] = new DiagnosticSlot(i, All[i].Name, All[i].Category, probability, active);
        }
        return slots;
    }

    private static float Sigmoid(float x) => 1.0f / (1.0f + MathF.Exp(-x));
}

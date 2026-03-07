namespace SharedDriver.Helpers;

public static class ByteHelper
{
    // 1. Converts bytes to a Hex string: "0A 1B FF" (Best for debugging)
    public static string ToHexString(byte[]? data)
    {
        return data == null ? "null" :
                   // Convert.ToHexString is available in modern .NET
                   // It produces "0A1BFF", we can use BitConverter for hyphens
                   // or a simple Join for spaces.
                   BitConverter.ToString(data).Replace("-", " ");
    }

    // 2. Converts bytes to actual text: "Hello World" (Best for readable data)
    public static string ToUtf8String(byte[]? data)
    {
        return data == null ? "null" : System.Text.Encoding.UTF8.GetString(data);
    }

    // 3. A "Pretty Print" version for your DebugStreamReader
    public static void PrintDebug(byte[] data, string label = "Data")
    {
        string hex  = ToHexString(data);
        string text = ToUtf8String(data);
        Console.WriteLine($"[{label}] Hex: {hex} | Text: {text}");
    }
}

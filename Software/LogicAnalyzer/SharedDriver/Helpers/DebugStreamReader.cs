namespace SharedDriver.Helpers;

public class DebugStreamReader : StreamReader
{
    public DebugStreamReader(Stream stream) : base(stream) { }
    public DebugStreamReader(string path) : base(path) { }
    public override string? ReadLine()
    {
        // Call the base StreamReader.ReadLine logic
        string? line = base.ReadLine();

        // Print to stdout (standard output)
        if (line != null)
        {
            Console.WriteLine(line);
        }

        return line;
    }
}

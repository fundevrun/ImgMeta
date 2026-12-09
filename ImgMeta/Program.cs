using System.Text;
using ImgMeta;

Console.OutputEncoding = new UTF8Encoding(false);
try
{
    var options = CliParser.Parse(args);
    if (options is null)
    {
        Console.WriteLine(CliParser.Usage);
        return Commands.Ok;
    }
    return Commands.Run(options, Console.Out, Console.Error);
}
catch (UsageException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(CliParser.Usage);
    return Commands.UsageError;
}

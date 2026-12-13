namespace Configurator.Cli.IO;

internal interface ICliInput
{
    ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken);
}


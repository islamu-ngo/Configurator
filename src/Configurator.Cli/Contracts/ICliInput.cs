namespace Configurator.Cli;

internal interface ICliInput
{
    ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken);
}


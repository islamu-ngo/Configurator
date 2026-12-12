using Configurator.Cli;

return await CliProgram.RunAsync(args).ConfigureAwait(continueOnCapturedContext: false);

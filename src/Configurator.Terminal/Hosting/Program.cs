using Configurator.Terminal.Hosting;

return await TerminalProgram.RunAsync(args).ConfigureAwait(continueOnCapturedContext: false);

using StarTours.Admin;

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, interrupt) => { interrupt.Cancel = true; shutdown.Cancel(); };
return await AdminCommand.Run(args, Console.Out, Console.Error, cancellationToken: shutdown.Token);

using System.Text.Json;
using MigrationGuard.LockLab;

// The same command as in MigrationGuard.LockLab: migrate <engine>.
Console.WriteLine(JsonSerializer.Serialize(TransactionProbe.RunFromCommandLine(args[1])));

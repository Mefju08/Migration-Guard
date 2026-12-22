using System.Text.Json;
using MigrationGuard.LockLab;

// The same command as in MigrationGuard.LockLab: migrate <connection string of the lab's throwaway server>.
Console.WriteLine(JsonSerializer.Serialize(TransactionProbe.Run(args[1])));

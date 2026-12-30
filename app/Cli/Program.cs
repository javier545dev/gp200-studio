using Gp200.Replica;

return await RunAsync(args);

static async Task<int> RunAsync(string[] args)
{
    if (args.Length != 1)
    {
        Usage();
        return 2;
    }

    try
    {
        switch (args[0])
        {
            case "ports":
                PrintPorts("Input", ReadOnlyMidi.InputPorts());
                PrintPorts("Output", ReadOnlyMidi.OutputPorts());
                return 0;
            case "identity":
                PrintRecords(await ReadOnlyMidi.QueryAsync(ReadQuery.Identity));
                return 0;
            case "read-active":
                var response = await ReadOnlyMidi.QueryAsync(ReadQuery.ActivePreset);
                Console.WriteLine($"Slot: {response.VerifiedActiveSlot ?? response.RequestedSlot}");
                PrintRecords(response);
                return 0;
            default:
                Usage();
                return 2;
        }
    }
    catch (Exception error)
    {
        Console.Error.WriteLine(error.Message);
        return 1;
    }
}

static void PrintPorts(string direction, IReadOnlyList<(uint Id, string Name)> ports)
{
    Console.WriteLine($"{direction} ports:");
    foreach (var port in ports) Console.WriteLine($"{port.Id}: {port.Name}");
}

static void PrintRecords(DeviceResponse response)
{
    foreach (WireRecord record in response.Records)
        Console.WriteLine($"Type: 0x{record.Type:X4}; Length: {record.Value.Length}; Data: {Convert.ToHexString(record.Value)}");
}

static void Usage() => Console.Error.WriteLine("Usage: gp200-cli <ports|identity|read-active>");

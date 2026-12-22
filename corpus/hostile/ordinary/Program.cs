using Newtonsoft.Json;

File.WriteAllText(args[0], JsonConvert.SerializeObject(new
{
    project = "ordinary",
    package = typeof(JsonConvert).Assembly.GetName().Name,
}));

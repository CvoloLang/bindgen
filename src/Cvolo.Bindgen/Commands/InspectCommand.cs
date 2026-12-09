using System.CommandLine;
using Cvolo.Bindgen.Core.Output;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Options;

namespace Cvolo.Bindgen.Commands;

internal sealed class InspectCommand : Command
{
    public InspectCommand(BindingPipeline pipeline) : base("inspect", "Parse and normalize input without writing generated Cvolo files.")
    {
        var options = new BindgenOptions();
        options.AddTo(this);
        var jsonOption = new Option<bool>("--json") { Description = "Print normalized BindingModel JSON." };
        Add(jsonOption);

        SetAction(parseResult =>
        {
            var request = options.Read(parseResult, outputRequired: false);
            var result = pipeline.RunAsync(request, writeOutput: false).GetAwaiter().GetResult();
            ConsoleDiagnostics.Print(result.Diagnostics);
            if (!result.Success || result.Model is null)
            {
                return 1;
            }

            if (parseResult.GetValue(jsonOption))
            {
                Console.WriteLine(BindingModelJsonSerializer.Serialize(result.Model, request.InputPath));
                return 0;
            }

            Console.WriteLine($"source:       {result.Model.SourceKind} / {result.Model.SourceName}");
            Console.WriteLine($"functions:    {result.Model.Functions.Count()}");
            Console.WriteLine($"constants:    {result.Model.Constants.Count()}");
            Console.WriteLine($"structs:      {result.Model.Structs.Count()}");
            Console.WriteLine($"unions:       {result.Model.Unions.Count()}");
            Console.WriteLine($"enums:        {result.Model.Enums.Count()}");
            Console.WriteLine($"aliases:      {result.Model.Aliases.Count()}");
            Console.WriteLine($"callbacks:    {result.Model.Callbacks.Count()}");
            foreach (var pair in result.Model.Metadata.OrderBy(x => x.Key, StringComparer.Ordinal))
                Console.WriteLine($"{pair.Key}: {pair.Value}");
            return 0;
        });
    }
}

using System.CommandLine;
using Cvolo.Bindgen.Core.Pipeline;
using Cvolo.Bindgen.Options;

namespace Cvolo.Bindgen.Commands;

internal sealed class GenerateCommand : Command
{
    public GenerateCommand(BindingPipeline pipeline) : base("generate", "Generate Cvolo bindings from a native API source.")
    {
        var options = new BindgenOptions();
        options.AddTo(this);

        SetAction(parseResult =>
        {
            var request = options.Read(parseResult, outputRequired: true);
            var result = pipeline.RunAsync(request, writeOutput: true).GetAwaiter().GetResult();
            ConsoleDiagnostics.Print(result.Diagnostics);
            if (!result.Success || result.Model is null)
            {
                return 1;
            }

            Console.WriteLine($"Generated {result.Model.Declarations.Count} declarations -> {request.OutputDirectory}");
            Console.WriteLine($"  functions: {result.Model.Functions.Count()}");
            Console.WriteLine($"  constants: {result.Model.Constants.Count()}");
            Console.WriteLine($"  structs:   {result.Model.Structs.Count()}");
            Console.WriteLine($"  unions:    {result.Model.Unions.Count()}");
            Console.WriteLine($"  enums:     {result.Model.Enums.Count()}");
            Console.WriteLine($"  callbacks: {result.Model.Callbacks.Count()}");
            return 0;
        });
    }
}

using Cvolo.Bindgen.Core.Models.Declarations;

namespace Cvolo.Bindgen.Core.Models;

public sealed class BindingModel
{
    private readonly List<BindingDeclaration> _declarations = [];
    private readonly Dictionary<string, string> _metadata = new(StringComparer.Ordinal);

    public BindingModel(string sourceName, string sourceKind)
    {
        SourceName = sourceName;
        SourceKind = sourceKind;
    }

    public string SourceName { get; }
    public string SourceKind { get; }
    public IReadOnlyList<BindingDeclaration> Declarations => _declarations;
    public IDictionary<string, string> Metadata => _metadata;

    public IEnumerable<FunctionDeclaration> Functions => _declarations.OfType<FunctionDeclaration>();
    public IEnumerable<StructDeclaration> Structs => _declarations.OfType<StructDeclaration>();
    public IEnumerable<UnionDeclaration> Unions => _declarations.OfType<UnionDeclaration>();
    public IEnumerable<EnumDeclaration> Enums => _declarations.OfType<EnumDeclaration>();
    public IEnumerable<AliasDeclaration> Aliases => _declarations.OfType<AliasDeclaration>();
    public IEnumerable<CallbackDeclaration> Callbacks => _declarations.OfType<CallbackDeclaration>();
    public IEnumerable<GlobalDeclaration> Globals => _declarations.OfType<GlobalDeclaration>();
    public IEnumerable<ConstantDeclaration> Constants => _declarations.OfType<ConstantDeclaration>();

    public void Add(BindingDeclaration declaration) => _declarations.Add(declaration);
    public void AddRange(IEnumerable<BindingDeclaration> declarations) => _declarations.AddRange(declarations);

    public TDeclaration? Find<TDeclaration>(string nativeName)
        where TDeclaration : BindingDeclaration
        => _declarations.OfType<TDeclaration>()
            .FirstOrDefault(d => string.Equals(d.NativeName, nativeName, StringComparison.Ordinal));
}

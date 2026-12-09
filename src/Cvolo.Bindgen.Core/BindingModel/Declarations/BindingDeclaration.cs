using System.Text.Json.Serialization;
using Cvolo.Bindgen.Core.Models.Metadata;

namespace Cvolo.Bindgen.Core.Models.Declarations;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(FunctionDeclaration), "function")]
[JsonDerivedType(typeof(StructDeclaration), "struct")]
[JsonDerivedType(typeof(UnionDeclaration), "union")]
[JsonDerivedType(typeof(EnumDeclaration), "enum")]
[JsonDerivedType(typeof(AliasDeclaration), "alias")]
[JsonDerivedType(typeof(CallbackDeclaration), "callback")]
[JsonDerivedType(typeof(ConstantDeclaration), "constant")]
[JsonDerivedType(typeof(GlobalDeclaration), "global")]
public abstract record BindingDeclaration(string NativeName)
{
    public Documentation? Documentation { get; set; }
    public SourceLocation? Location { get; set; }
    public Availability? Availability { get; set; }
}

using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Models.Declarations;
using Cvolo.Bindgen.Core.Models.Types;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Materializes inline function pointers in emitted type positions as named
/// Cvolo delegates. The native model remains unchanged for ABI validation and JSON.
/// </summary>
internal static class InlineCallbackLowering
{
    public static BindingModel Lower(BindingModel model)
    {
        var lowered = new BindingModel(model.SourceName, model.SourceKind);
        foreach (var (key, value) in model.Metadata)
        {
            lowered.Metadata[key] = value;
        }

        var usedNames = model.Declarations.Select(declaration => declaration.NativeName).ToHashSet(StringComparer.Ordinal);
        foreach (var declaration in model.Declarations)
        {
            switch (declaration)
            {
                case FunctionDeclaration function:
                    lowered.Add(function with
                    {
                        ReturnType = LowerType(function.ReturnType, function.NativeName + "_return_proc", function),
                        Parameters = LowerParameters(function.Parameters, function.NativeName, function)
                    });
                    break;
                case CallbackDeclaration callback:
                    lowered.Add(callback with
                    {
                        ReturnType = LowerType(callback.ReturnType, callback.NativeName + "_return_proc", callback),
                        Parameters = LowerParameters(callback.Parameters, callback.NativeName, callback)
                    });
                    break;
                case StructDeclaration { IsOpaque: false } record:
                    lowered.Add(record with { Fields = LowerFields(record.Fields, record) });
                    break;
                case UnionDeclaration { IsOpaque: false } union:
                    lowered.Add(union with { Fields = LowerFields(union.Fields, union) });
                    break;
                case AliasDeclaration alias:
                    lowered.Add(alias with { TargetType = LowerType(alias.TargetType, alias.NativeName + "_proc", alias) });
                    break;
                case GlobalDeclaration global:
                    lowered.Add(global with { Type = LowerType(global.Type, global.NativeName + "_proc", global) });
                    break;
                default:
                    lowered.Add(declaration);
                    break;
            }
        }

        return lowered;

        Parameter[] LowerParameters(IReadOnlyList<Parameter> parameters, string ownerName, BindingDeclaration owner)
        {
            return parameters.Select(parameter => parameter with
            {
                Type = LowerType(parameter.Type, ownerName + "_" + parameter.Name + "_proc", owner)
            }).ToArray();
        }

        Field[] LowerFields(IReadOnlyList<Field> fields, BindingDeclaration owner)
        {
            return fields.Select(field => field with
            {
                Type = LowerType(field.Type, owner.NativeName + "_" + field.Name + "_proc", owner)
            }).ToArray();
        }

        BindingType LowerType(BindingType type, string baseName, BindingDeclaration owner)
        {
            if (type is ArrayType array)
                return array with { ElementType = LowerType(array.ElementType, baseName, owner) };

            // A pointer to a function pointer is already lowered to an address
            // slot by the mapper, so do not materialize its erased signature.
            if (type is not FunctionPointerType callback)
                return type;

            var name = baseName;
            for (var suffix = 2; !usedNames.Add(name); suffix++)
            {
                name = baseName + "_" + suffix;
            }

            var returnType = LowerType(callback.ReturnType, name + "_return_proc", owner);
            var parameters = LowerParameters(callback.Parameters, name, owner);
            lowered.Add(new CallbackDeclaration(name, returnType, parameters, callback.CallingConvention)
            {
                IsVariadic = callback.IsVariadic,
                HasPrototype = callback.HasPrototype,
                Location = owner.Location
            });

            return new NamedType(name);
        }
    }
}

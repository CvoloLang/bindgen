using Cvolo.Bindgen.Core.Models;
using Cvolo.Bindgen.Core.Profiles;

namespace Cvolo.Bindgen.Core.Output;

/// <summary>
/// Carries the original model for inspection and the emission model after
/// callback lowering, together with the single resolved naming policy.
/// Neither emission stage may independently rename native declarations.
/// </summary>
internal sealed record PreparedBinding(BindingModel NativeModel, BindingModel Model, BindingProfile Profile);

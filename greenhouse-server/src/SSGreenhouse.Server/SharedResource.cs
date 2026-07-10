namespace SSGreenhouse.Server;

/// <summary>
/// Marker type for the shared string resources (<c>Resources/SharedResource.resx</c>).
///
/// It deliberately lives in the assembly's root namespace: the resource manager builds the
/// resource name from the type's namespace after stripping the root and prepending
/// <c>ResourcesPath</c>. Move this into a sub-namespace and lookups silently fall back to
/// the resource key instead of the translation.
/// </summary>
public sealed class SharedResource;

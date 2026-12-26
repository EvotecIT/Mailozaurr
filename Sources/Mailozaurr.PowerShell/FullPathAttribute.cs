namespace Mailozaurr.PowerShell;

/// <summary>Binds file and folder objects to a list of paths by their full path. Windows PowerShell would use the name without the folder.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class FullPathAttribute : ArgumentTransformationAttribute {
    /// <inheritdoc />
    public override object Transform(EngineIntrinsics engineIntrinsics, object inputData) => inputData switch {
        object[] items => items.Select(GetPath).ToArray(),
        _ => GetPath(inputData)
    };

    private static object GetPath(object input) => (input is PSObject wrapped ? wrapped.BaseObject : input) is FileSystemInfo item ? item.FullName : input;
}

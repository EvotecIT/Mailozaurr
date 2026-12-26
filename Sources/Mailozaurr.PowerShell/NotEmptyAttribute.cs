using System.Management.Automation;

namespace Mailozaurr.PowerShell;

/// <summary>Refuses an empty value, such as an unset variable, before PowerShell turns it into 0 or an empty name.</summary>
internal sealed class NotEmptyAttribute : ArgumentTransformationAttribute {
    public override object Transform(EngineIntrinsics engineIntrinsics, object inputData) {
        object? value = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        if (value == null || value == System.Management.Automation.Internal.AutomationNull.Value || value is string text && string.IsNullOrWhiteSpace(text)) {
            throw new ArgumentTransformationMetadataException("The value is empty. Give it a value or leave the parameter out.");
        }

        return inputData;
    }
}

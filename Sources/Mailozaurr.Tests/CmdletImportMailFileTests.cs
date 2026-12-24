using Mailozaurr.PowerShell;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Management.Automation;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace Mailozaurr.Tests;

public class CmdletImportMailFileTests {
    [Fact]
    public void ProcessRecordAsync_EmptyPath_Warns() {
        var cmdlet = new CmdletImportMailFile { InputPath = " " };

        var (outputs, warnings, errors) = InvokeAndCapture(cmdlet);

        Assert.Empty(outputs);
        Assert.Empty(errors);
        Assert.Single(warnings);
        Assert.Contains("File path is empty", warnings[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VerifySignature_IsExposedAsPowerShellParameter() {
        PropertyInfo property = typeof(CmdletImportMailFile).GetProperty(
            nameof(CmdletImportMailFile.VerifySignature))!;

        Assert.Equal(typeof(SwitchParameter), property.PropertyType);
        Assert.NotNull(property.GetCustomAttribute<ParameterAttribute>());
    }

    private static (List<object?> Outputs, List<string> Warnings, List<ErrorRecord> Errors) InvokeAndCapture(
        CmdletImportMailFile cmdlet) {
        var asyncType = typeof(AsyncPSCmdlet);
        var pipelineItemType = asyncType.GetNestedType("PipelineItem", BindingFlags.NonPublic)!;
        var outPipeType = typeof(BlockingCollection<>).MakeGenericType(pipelineItemType);

        var outPipe = Activator.CreateInstance(outPipeType)!;

        var outPipeField = asyncType.GetField("_currentOutPipe", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var lifecycleField = asyncType.GetField("_asyncLifecycleStarted", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var activeGenerationField = asyncType.GetField("_activeHookGeneration", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var acceptingGenerationField = asyncType.GetField("_acceptingHookWritesGeneration", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var hookGenerationField = asyncType.GetField("_hookGeneration", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var hookGeneration = (AsyncLocal<long>)hookGenerationField.GetValue(cmdlet)!;
        outPipeField.SetValue(cmdlet, outPipe);
        lifecycleField.SetValue(cmdlet, 1);
        activeGenerationField.SetValue(cmdlet, 1L);
        acceptingGenerationField.SetValue(cmdlet, 1L);
        hookGeneration.Value = 1L;

        var method = typeof(CmdletImportMailFile).GetMethod("ProcessRecordAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var task = (Task)method.Invoke(cmdlet, null)!;
        task.GetAwaiter().GetResult();

        var outputs = new List<object?>();
        var warnings = new List<string>();
        var errors = new List<ErrorRecord>();
        var items = (Array)outPipeType.GetMethod("ToArray")!.Invoke(outPipe, null)!;
        var valueProperty = pipelineItemType.GetProperty("Value")!;
        var typeProperty = pipelineItemType.GetProperty("Type")!;

        foreach (var item in items) {
            var data = valueProperty.GetValue(item);
            var pipeline = typeProperty.GetValue(item)?.ToString();
            if (string.Equals(pipeline, "Output", StringComparison.Ordinal) || string.Equals(pipeline, "OutputEnumerate", StringComparison.Ordinal)) {
                outputs.Add(data);
            } else if (string.Equals(pipeline, "Warning", StringComparison.Ordinal)) {
                warnings.Add(data?.ToString() ?? string.Empty);
            } else if (string.Equals(pipeline, "Error", StringComparison.Ordinal)) {
                errors.Add(Assert.IsType<ErrorRecord>(data));
            }
        }

        outPipeField.SetValue(cmdlet, null);
        lifecycleField.SetValue(cmdlet, 0);
        activeGenerationField.SetValue(cmdlet, 0L);
        acceptingGenerationField.SetValue(cmdlet, 0L);
        hookGeneration.Value = 0L;

        return (outputs, warnings, errors);
    }
}

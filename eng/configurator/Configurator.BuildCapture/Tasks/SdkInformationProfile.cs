using static Configurator.BuildCapture.CaptureSession;

namespace Configurator.BuildCapture;

/// <summary>Only the fixed linker progress message has no variable formatting or file inputs.</summary>
internal static class SdkInformationProfile
{
    internal const string Name = "NETSdkInformation";
    internal const string Resource = "ILLinkRunning";
    internal const string Refusal = "CAPTURE_SDK_INFORMATION_UNADMITTED";

    internal static void Validate(CapturedInvocation invocation) =>
        Require(invocation.Target == "_RunILLink"
            && invocation.Assembly.Path == $"sdk/sdk/{SdkVersion}/Sdks/Microsoft.NET.Sdk/tools/net10.0/Microsoft.NET.Build.Tasks.dll"
            && invocation.Transformations is []
            && invocation.Parameters is [{ Name: "ResourceName", Type: "System.String", Inputs: [], Value: var value }]
            && Canonical(value).AsSpan().SequenceEqual(Canonical(new { sha256 = Hash(Canonical(Resource)) })), Refusal);
}

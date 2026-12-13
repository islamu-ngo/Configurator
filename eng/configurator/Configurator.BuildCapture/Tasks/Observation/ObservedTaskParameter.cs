using Microsoft.Build.Framework;

namespace Configurator.BuildCapture;

/// <summary>Normalizes recorded task values identically at the consumer and the logger boundary.</summary>
internal static class ObservedTaskParameter
{
    internal static object? Describe(object? value, CaptureObserver observer) => value switch
    {
        null => null,
        string text => observer.NormalizeSetting(text),
        bool or int or long or double or decimal => value,
        Enum enumeration => enumeration.ToString(),
        ITaskItem item => new
        {
            item = observer.NormalizeSetting(item.ItemSpec),
            metadata = item.CloneCustomMetadata().Keys.Cast<string>()
                .Order(StringComparer.Ordinal)
                .Select(name => new { name, value = observer.NormalizeSetting(item.GetMetadata(name)) }).ToArray()
        },
        System.Collections.IEnumerable items => items.Cast<object?>().Select(entry => Describe(entry, observer)).ToArray(),
        _ => throw new CaptureException("CAPTURE_PARAMETER_CATEGORY_UNSUPPORTED_" + value.GetType().Name)
    };
}

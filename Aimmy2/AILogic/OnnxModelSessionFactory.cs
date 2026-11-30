using Microsoft.ML.OnnxRuntime;
using Other;

namespace Aimmy2.AILogic
{
    internal static class OnnxModelSessionFactory
    {
        internal const int DefaultAdapterIndex = 0;
        private static SessionOptions CreateDefaultOptions(bool useDirectML)
        {
            return new SessionOptions
            {
                EnableCpuMemArena = true,
                EnableMemoryPattern = false,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                InterOpNumThreads = 1,
                IntraOpNumThreads = useDirectML ? 1 : 4
            };
        }

        internal static OnnxModelLoadResult Load(string modelPath, bool useDirectML, DirectMlGpuContext? gpuContext = null,
            int imageSize = 0, IReadOnlyDictionary<string, NodeMetadata>? sourceInputs = null)
        {
            InferenceSession? session = null;
            try
            {
                // Read the exporter's actual symbols once. Keep its original metadata
                // so a specialized session still supports UI and benchmark size changes.
                if (sourceInputs == null)
                {
                    session = OpenSession();
                    sourceInputs = session.InputMetadata;
                }
                if (useDirectML && imageSize > 0 && sourceInputs.Count == 1 &&
                    InputOverrides(sourceInputs.First().Value, imageSize) is { Count: > 0 } dimensions)
                {
                    try
                    {
                        var specialized = OpenSession(dimensions);
                        session?.Dispose();
                        session = specialized;
                    }
                    catch (OnnxRuntimeException ex)
                    {
                        LogManager.Log(LogManager.LogLevel.Warning, $"Could not specialize DirectML for {imageSize}px. Using dynamic shapes: {ex.Message}");
                    }
                }
                session ??= OpenSession();
                var result = new OnnxModelLoadResult(session, new List<string>(session.OutputMetadata.Keys), sourceInputs);
                session = null;
                return result;
            }
            finally
            {
                session?.Dispose();
            }

            InferenceSession OpenSession(Dictionary<string, long>? dimensions = null)
            {
                using var options = CreateDefaultOptions(useDirectML);
                if (dimensions != null)
                    foreach (var (name, value) in dimensions)
                        options.AddFreeDimensionOverrideByName(name, value);
                if (useDirectML)
                {
                    options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
                    if (gpuContext != null) gpuContext.AppendExecutionProvider(options);
                    else options.AppendExecutionProvider_DML(DefaultAdapterIndex);
                }
                else options.AppendExecutionProvider_CPU();
                return new InferenceSession(modelPath, options);
            }
        }

        private static Dictionary<string, long>? InputOverrides(NodeMetadata input, int imageSize)
        {
            if (!input.IsTensor || input.Dimensions.Length != 4 || input.SymbolicDimensions.Length != 4) return null;
            ReadOnlySpan<int> expected = [1, 3, imageSize, imageSize];
            Dictionary<string, long>? dimensions = null;
            for (int axis = 0; axis < expected.Length; axis++)
            {
                int declared = input.Dimensions[axis];
                if (declared != -1)
                {
                    if (declared != expected[axis]) return null;
                    continue;
                }
                string name = input.SymbolicDimensions[axis];
                if (string.IsNullOrEmpty(name)) continue;
                dimensions ??= new(StringComparer.Ordinal);
                if (dimensions.TryGetValue(name, out long value) && value != expected[axis]) return null;
                dimensions[name] = expected[axis];
            }
            return dimensions;
        }
    }

    internal sealed record OnnxModelLoadResult(InferenceSession Session, List<string> OutputNames,
        IReadOnlyDictionary<string, NodeMetadata> SourceInputs);
}

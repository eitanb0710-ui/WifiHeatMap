using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

// Exercise the exact model interface used by IndoorAreaMask. This is a
// compatibility check, not a room-classification accuracy experiment.
if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Usage: ModelCheck <existing floorplan_ai.onnx>");
    return 2;
}

try
{
    const int size = 512;
    using var session = new InferenceSession(Path.GetFullPath(args[0]));
    if (session.InputMetadata.Count != 1 ||
        !session.InputMetadata.TryGetValue("image", out var inputMeta) ||
        inputMeta.ElementType != typeof(float) ||
        !Compatible(inputMeta.Dimensions, new[] { 1, 3, size, size }))
        throw new InvalidDataException("Expected one float RGB input named image [1,3,512,512].");
    if (!session.OutputMetadata.TryGetValue("segmentation", out var outputMeta) ||
        outputMeta.ElementType != typeof(float) ||
        !Compatible(outputMeta.Dimensions, new[] { 1, 44, size, size }))
        throw new InvalidDataException("Expected float segmentation output [1,44,512,512].");

    var image = new DenseTensor<float>(new[] { 1, 3, size, size });
    image.Buffer.Span.Fill(1f); // white pixels, normalized as in the client
    // Add a synthetic dark outline to exercise varied inputs.
    for (int c = 0; c < 3; c++)
        for (int p = 64; p < 448; p++)
        {
            image[0,c,64,p] = image[0,c,447,p] = -1f;
            image[0,c,p,64] = image[0,c,p,447] = -1f;
        }

    using var outputs = session.Run(new[] { NamedOnnxValue.CreateFromTensor("image", image) });
    var result = outputs.First(v => v.Name == "segmentation").AsTensor<float>();
    if (!result.Dimensions.SequenceEqual(new[] { 1, 44, size, size }))
        throw new InvalidDataException("Inference returned an unexpected output shape.");
    foreach (float value in result)
        if (!float.IsFinite(value))
            throw new InvalidDataException("Inference returned non-finite logits.");

    Console.WriteLine("PASS: model opened; float image [1,3,512,512] -> finite segmentation [1,44,512,512].");
    Console.WriteLine("This does not establish model provenance, semantic class order or prediction accuracy.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"MODEL CHECK FAILED: {ex.Message}");
    return 1;
}

static bool Compatible(int[] dimensions, int[] expected) =>
    dimensions.Length == expected.Length &&
    dimensions.Zip(expected).All(pair => pair.First < 0 || pair.First == pair.Second);

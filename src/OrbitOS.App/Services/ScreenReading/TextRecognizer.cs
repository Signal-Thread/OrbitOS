using Microsoft.ML.OnnxRuntime;
using RapidOcrNet;
using SkiaSharp;

namespace OrbitOS.App.Services.ScreenReading;

/// <summary>Finds and reads the text in a picture, on this PC, with the PaddleOCR models that ship with the app.</summary>
public sealed class TextRecognizer : IDisposable
{
    // The game needs the processor more. The text is upright, so there is no need to look for turned lines.
    private const int Threads = 1;
    private static readonly RapidOcrOptions Options = RapidOcrOptions.Default with { DoAngle = false };

    private readonly RapidOcr _ocr = new();

    /// <summary>Loads the models.</summary>
    public TextRecognizer()
    {
        // On by default in the Windows build of ONNX Runtime: usage events for Windows' own diagnostics.
        OrtEnv.Instance().DisableTelemetryEvents();
        var models = Path.Combine(AppContext.BaseDirectory, "models", "v5");
        _ocr.InitModels(
            Path.Combine(models, "ch_PP-OCRv5_mobile_det.onnx"),
            Path.Combine(models, "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx"),
            Path.Combine(models, "latin_PP-OCRv5_rec_mobile_infer.onnx"),
            Path.Combine(models, "ppocrv5_latin_dict.txt"),
            Threads);
    }

    /// <summary>Every line of text in <paramref name="picture"/>.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="detail">See <see cref="ScreenArea.Detail"/>.</param>
    public IReadOnlyList<ScreenLine> Read(SKBitmap picture, int detail = 800)
        => _ocr.Detect(picture, Options with { ImgResize = detail }).TextBlocks.Where(b => !string.IsNullOrWhiteSpace(b.Text))
            .Select(b => new ScreenLine(b.Text, b.BoxPoints.Min(p => p.X), b.BoxPoints.Min(p => p.Y), b.BoxPoints.Max(p => p.X), b.BoxPoints.Max(p => p.Y)))
            .ToList();

    /// <inheritdoc />
    public void Dispose() => _ocr.Dispose();
}

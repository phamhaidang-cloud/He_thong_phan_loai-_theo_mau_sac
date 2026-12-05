using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using CvSize = OpenCvSharp.Size;

namespace ColorSortHMI.Services
{
    public class OnnxPrediction
    {
        public string BestLabel { get; set; } = "none";
        public float BestConfidence { get; set; }
        public float RedScore { get; set; }
        public float YellowScore { get; set; }
        public float BlueScore { get; set; }
    }

    public class ColorClassifier : IDisposable
    {
        private readonly InferenceSession _session;
        private readonly string _inputName;

        // Thứ tự nhãn mặc định của PyTorch ImageFolder (alphabetical: blue, red, yellow).
        // Đảm bảo trùng khớp với class_to_idx lúc huấn luyện ResNet18.
        private readonly string[] _labels = { "blue", "red", "yellow" };

        private static readonly float[] Mean = { 0.485f, 0.456f, 0.406f };
        private static readonly float[] Std = { 0.229f, 0.224f, 0.225f };

        public string ModelFileName { get; }

        public ColorClassifier(string modelPath)
        {
            ModelFileName = System.IO.Path.GetFileName(modelPath);
            _session = new InferenceSession(modelPath);
            _inputName = _session.InputMetadata.Keys.First();
        }

        public OnnxPrediction Predict(Mat bgrImage)
        {
            using var resized = new Mat();
            using var rgb = new Mat();

            Cv2.Resize(bgrImage, resized, new CvSize(224, 224));
            Cv2.CvtColor(resized, rgb, ColorConversionCodes.BGR2RGB);

            var tensor = new DenseTensor<float>(new[] { 1, 3, 224, 224 });

            for (int y = 0; y < 224; y++)
            {
                for (int x = 0; x < 224; x++)
                {
                    Vec3b pixel = rgb.At<Vec3b>(y, x);
                    tensor[0, 0, y, x] = (pixel.Item0 / 255f - Mean[0]) / Std[0];
                    tensor[0, 1, y, x] = (pixel.Item1 / 255f - Mean[1]) / Std[1];
                    tensor[0, 2, y, x] = (pixel.Item2 / 255f - Mean[2]) / Std[2];
                }
            }

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor(_inputName, tensor)
            };

            using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> results = _session.Run(inputs);
            float[] logits = results.First().AsEnumerable<float>().ToArray();
            float[] probs = Softmax(logits);

            int bestIndex = 0;
            for (int i = 1; i < probs.Length; i++)
            {
                if (probs[i] > probs[bestIndex])
                    bestIndex = i;
            }

            var pred = new OnnxPrediction
            {
                BestLabel = bestIndex < _labels.Length ? _labels[bestIndex] : "none",
                BestConfidence = probs[bestIndex]
            };

            for (int i = 0; i < Math.Min(_labels.Length, probs.Length); i++)
            {
                if (_labels[i] == "red") pred.RedScore = probs[i];
                else if (_labels[i] == "yellow") pred.YellowScore = probs[i];
                else if (_labels[i] == "blue") pred.BlueScore = probs[i];
            }

            return pred;
        }

        private static float[] Softmax(float[] logits)
        {
            float maxLogit = logits.Max();
            float[] exps = logits.Select(x => MathF.Exp(x - maxLogit)).ToArray();
            float sum = exps.Sum();
            return exps.Select(x => x / sum).ToArray();
        }

        public void Dispose()
        {
            _session?.Dispose();
        }
    }
}

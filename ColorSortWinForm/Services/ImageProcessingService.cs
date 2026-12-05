using System;
using System.Diagnostics;
using ColorSortHMI.Models;
using OpenCvSharp;
using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;

namespace ColorSortHMI.Services
{
    public enum DetectionMode
    {
        HsvClassic,
        ResNet18Onnx
    }

    public enum MaskViewMode
    {
        AutoBest,
        RedOnly,
        YellowOnly,
        BlueOnly,
        Combined
    }

    public class VisionFrameResult : IDisposable
    {
        public Mat AnnotatedFrame { get; set; } = new Mat();
        public Mat PreprocessedRoi { get; set; } = new Mat();
        public Mat MaskPreviewBgr { get; set; } = new Mat();

        public bool ObjectDetected { get; set; }
        public string Label { get; set; } = "none";
        public float Confidence { get; set; }
        public float RedScore { get; set; }
        public float YellowScore { get; set; }
        public float BlueScore { get; set; }
        public double ObjectAreaPercent { get; set; }
        public double ProcessingTimeMs { get; set; }
        public string ModeName { get; set; } = "HSV";

        public void Dispose()
        {
            AnnotatedFrame?.Dispose();
            PreprocessedRoi?.Dispose();
            MaskPreviewBgr?.Dispose();
        }
    }

    public class ImageProcessingService
    {
        public VisionFrameResult ProcessFrame(
            Mat inputBgr,
            VisionConfig cfg,
            DetectionMode mode,
            MaskViewMode maskView,
            ColorClassifier? classifier)
        {
            var sw = Stopwatch.StartNew();
            var result = new VisionFrameResult
            {
                AnnotatedFrame = inputBgr.Clone(),
                ModeName = mode == DetectionMode.ResNet18Onnx && classifier != null ? "ResNet18" : "HSV"
            };

            // 1. Chuẩn hóa khung ROI nằm gọn trong ảnh gốc
            CvRect roi = ClampRoi(cfg, inputBgr.Width, inputBgr.Height);
            using var rawRoi = new Mat(inputBgr, roi);

            // 2. Tiền xử lý ảnh (Cân bằng trắng -> Sáng/Tương phản -> Khử nhiễu Gaussian)
            Mat procRoi = PreprocessRoi(rawRoi, cfg);
            result.PreprocessedRoi = procRoi;

            // 3. Phân đoạn HSV + Morphology (vừa phục vụ chế độ HSV, vừa phát hiện có vật trong ROI cho ResNet18)
            using var hsv = new Mat();
            Cv2.CvtColor(procRoi, hsv, ColorConversionCodes.BGR2HSV);

            using var redMask = BuildRedMask(hsv, cfg);
            using var yellowMask = BuildSingleMask(hsv, cfg.Yellow, cfg.MorphKernelSize);
            using var blueMask = BuildSingleMask(hsv, cfg.Blue, cfg.MorphKernelSize);

            double totalPixels = Math.Max(1.0, roi.Width * roi.Height);
            var (redArea, redBox) = FindLargestContour(redMask);
            var (yellowArea, yellowBox) = FindLargestContour(yellowMask);
            var (blueArea, blueBox) = FindLargestContour(blueMask);

            double redPct = (redArea / totalPixels) * 100.0;
            double yellowPct = (yellowArea / totalPixels) * 100.0;
            double bluePct = (blueArea / totalPixels) * 100.0;
            double maxColorPct = Math.Max(redPct, Math.Max(yellowPct, bluePct));

            result.ObjectAreaPercent = maxColorPct;
            result.ObjectDetected = maxColorPct >= cfg.MinObjectAreaPercent;

            CvRect bestBox = new CvRect();

            if (mode == DetectionMode.ResNet18Onnx && classifier != null)
            {
                if (result.ObjectDetected)
                {
                    OnnxPrediction pred = classifier.Predict(procRoi);
                    result.Label = pred.BestLabel;
                    result.Confidence = pred.BestConfidence;
                    result.RedScore = pred.RedScore;
                    result.YellowScore = pred.YellowScore;
                    result.BlueScore = pred.BlueScore;
                    bestBox = pred.BestLabel switch
                    {
                        "red" => redBox,
                        "yellow" => yellowBox,
                        "blue" => blueBox,
                        _ => new CvRect()
                    };
                }
                else
                {
                    result.Label = "none";
                    result.Confidence = 0f;
                }
            }
            else
            {
                // Chế độ xử lý ảnh cổ điển HSV
                double sumColorArea = redArea + yellowArea + blueArea;
                if (result.ObjectDetected && sumColorArea > 1.0)
                {
                    result.RedScore = (float)(redArea / sumColorArea);
                    result.YellowScore = (float)(yellowArea / sumColorArea);
                    result.BlueScore = (float)(blueArea / sumColorArea);

                    if (redArea >= yellowArea && redArea >= blueArea)
                    {
                        result.Label = "red";
                        result.Confidence = result.RedScore;
                        bestBox = redBox;
                    }
                    else if (yellowArea >= redArea && yellowArea >= blueArea)
                    {
                        result.Label = "yellow";
                        result.Confidence = result.YellowScore;
                        bestBox = yellowBox;
                    }
                    else
                    {
                        result.Label = "blue";
                        result.Confidence = result.BlueScore;
                        bestBox = blueBox;
                    }
                }
                else
                {
                    result.Label = "none";
                    result.Confidence = 0f;
                }
            }

            // 4. Tạo ảnh Mask Preview để hiển thị trên Tab Xử lý ảnh
            result.MaskPreviewBgr = BuildMaskPreview(maskView, result.Label, redMask, yellowMask, blueMask);

            // 5. Vẽ khung ROI, Bounding Box vật thể và nhãn lên ảnh hiển thị chính
            // Fixed green guide, independent of the detected color.
            Scalar roiColor = new Scalar(0, 255, 0);

            if (result.ObjectDetected && bestBox.Width > 5 && bestBox.Height > 5)
            {
                var globalBox = new CvRect(roi.X + bestBox.X, roi.Y + bestBox.Y, bestBox.Width, bestBox.Height);
                Cv2.Rectangle(result.AnnotatedFrame, globalBox, Scalar.White, 2);
            }

            sw.Stop();
            result.ProcessingTimeMs = sw.Elapsed.TotalMilliseconds;

            string banner = result.ObjectDetected
                ? $"{result.ModeName} | {result.Label.ToUpper()} ({result.Confidence * 100:F1}%) | Area {result.ObjectAreaPercent:F1}%"
                : $"{result.ModeName} | CHO VAT (Area {result.ObjectAreaPercent:F1}%)";

            int textY = Math.Max(26, roi.Y - 10);
            Cv2.Rectangle(
                result.AnnotatedFrame,
                new CvRect(Math.Max(0, roi.X - 2), Math.Max(0, textY - 22), Math.Min(result.AnnotatedFrame.Width - roi.X, 420), 28),
                new Scalar(20, 20, 20),
                -1);

            Cv2.PutText(
                result.AnnotatedFrame,
                banner,
                new CvPoint(Math.Max(4, roi.X + 4), textY),
                HersheyFonts.HersheySimplex,
                0.58,
                roiColor,
                2);

            // Draw last so the guide remains visible over other annotations.
            Cv2.Rectangle(result.AnnotatedFrame, roi, roiColor, 3);
            return result;
        }

        public static CvRect ClampRoi(VisionConfig cfg, int imgW, int imgH)
        {
            int w = Math.Clamp(cfg.RoiWidth, Math.Min(32, imgW), imgW);
            int h = Math.Clamp(cfg.RoiHeight, Math.Min(32, imgH), imgH);
            int x = cfg.CenterRoi ? (imgW - w) / 2 : Math.Clamp(cfg.RoiX, 0, imgW - w);
            int y = cfg.CenterRoi ? (imgH - h) / 2 : Math.Clamp(cfg.RoiY, 0, imgH - h);
            return new CvRect(x, y, w, h);
        }

        private static Mat PreprocessRoi(Mat rawRoi, VisionConfig cfg)
        {
            Mat current = rawRoi.Clone();

            if (cfg.EnableWhiteBalance)
            {
                Mat balanced = ApplyGrayWorldWhiteBalance(current);
                current.Dispose();
                current = balanced;
            }

            if (Math.Abs(cfg.ContrastAlpha - 1.0) > 0.01 || cfg.BrightnessBeta != 0)
            {
                Mat adjusted = new Mat();
                Cv2.ConvertScaleAbs(current, adjusted, cfg.ContrastAlpha, cfg.BrightnessBeta);
                current.Dispose();
                current = adjusted;
            }

            int blurK = MakeOdd(cfg.BlurKernelSize);
            if (blurK >= 3)
            {
                Mat blurred = new Mat();
                Cv2.GaussianBlur(current, blurred, new CvSize(blurK, blurK), 0);
                current.Dispose();
                current = blurred;
            }

            return current;
        }

        private static Mat ApplyGrayWorldWhiteBalance(Mat bgr)
        {
            Scalar mean = Cv2.Mean(bgr);
            double avg = (mean.Val0 + mean.Val1 + mean.Val2) / 3.0;

            double scaleB = Math.Clamp(avg / Math.Max(1.0, mean.Val0), 0.5, 2.0);
            double scaleG = Math.Clamp(avg / Math.Max(1.0, mean.Val1), 0.5, 2.0);
            double scaleR = Math.Clamp(avg / Math.Max(1.0, mean.Val2), 0.5, 2.0);

            Mat[] channels = Cv2.Split(bgr);
            try
            {
                Cv2.ConvertScaleAbs(channels[0], channels[0], scaleB, 0);
                Cv2.ConvertScaleAbs(channels[1], channels[1], scaleG, 0);
                Cv2.ConvertScaleAbs(channels[2], channels[2], scaleR, 0);
                Mat merged = new Mat();
                Cv2.Merge(channels, merged);
                return merged;
            }
            finally
            {
                foreach (var ch in channels) ch.Dispose();
            }
        }

        private static Mat BuildRedMask(Mat hsv, VisionConfig cfg)
        {
            using var m1 = new Mat();
            using var m2 = new Mat();
            var combined = new Mat();

            Cv2.InRange(hsv,
                new Scalar(cfg.RedLow.HMin, cfg.RedLow.SMin, cfg.RedLow.VMin),
                new Scalar(cfg.RedLow.HMax, cfg.RedLow.SMax, cfg.RedLow.VMax),
                m1);
            Cv2.InRange(hsv,
                new Scalar(cfg.RedHigh.HMin, cfg.RedHigh.SMin, cfg.RedHigh.VMin),
                new Scalar(cfg.RedHigh.HMax, cfg.RedHigh.SMax, cfg.RedHigh.VMax),
                m2);

            Cv2.BitwiseOr(m1, m2, combined);
            ApplyMorphology(combined, cfg.MorphKernelSize);
            return combined;
        }

        private static Mat BuildSingleMask(Mat hsv, HsvRange range, int morphKernel)
        {
            var mask = new Mat();
            Cv2.InRange(hsv,
                new Scalar(range.HMin, range.SMin, range.VMin),
                new Scalar(range.HMax, range.SMax, range.VMax),
                mask);
            ApplyMorphology(mask, morphKernel);
            return mask;
        }

        private static void ApplyMorphology(Mat mask, int kernelSize)
        {
            int k = MakeOdd(kernelSize);
            if (k < 3) return;

            using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new CvSize(k, k));
            Cv2.MorphologyEx(mask, mask, MorphTypes.Open, kernel);
            Cv2.MorphologyEx(mask, mask, MorphTypes.Close, kernel);
        }

        private static (double Area, CvRect BoundingBox) FindLargestContour(Mat mask)
        {
            Cv2.FindContours(mask, out CvPoint[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            double maxArea = 0;
            CvRect bestRect = new CvRect();

            foreach (var contour in contours)
            {
                double area = Cv2.ContourArea(contour);
                if (area > maxArea)
                {
                    maxArea = area;
                    bestRect = Cv2.BoundingRect(contour);
                }
            }

            return (maxArea, bestRect);
        }

        private static Mat BuildMaskPreview(MaskViewMode viewMode, string bestLabel, Mat redMask, Mat yellowMask, Mat blueMask)
        {
            Mat preview = new Mat(redMask.Rows, redMask.Cols, MatType.CV_8UC3, Scalar.Black);

            if (viewMode == MaskViewMode.Combined)
            {
                preview.SetTo(new Scalar(40, 40, 235), redMask);
                preview.SetTo(new Scalar(0, 215, 255), yellowMask);
                preview.SetTo(new Scalar(245, 130, 30), blueMask);
                return preview;
            }

            MaskViewMode resolved = viewMode;
            if (resolved == MaskViewMode.AutoBest)
            {
                resolved = bestLabel switch
                {
                    "red" => MaskViewMode.RedOnly,
                    "yellow" => MaskViewMode.YellowOnly,
                    "blue" => MaskViewMode.BlueOnly,
                    _ => MaskViewMode.Combined
                };
            }

            switch (resolved)
            {
                case MaskViewMode.RedOnly:
                    preview.SetTo(new Scalar(40, 40, 235), redMask);
                    break;
                case MaskViewMode.YellowOnly:
                    preview.SetTo(new Scalar(0, 215, 255), yellowMask);
                    break;
                case MaskViewMode.BlueOnly:
                    preview.SetTo(new Scalar(245, 130, 30), blueMask);
                    break;
                default:
                    preview.SetTo(new Scalar(40, 40, 235), redMask);
                    preview.SetTo(new Scalar(0, 215, 255), yellowMask);
                    preview.SetTo(new Scalar(245, 130, 30), blueMask);
                    break;
            }

            return preview;
        }

        private static int MakeOdd(int value)
        {
            if (value <= 1) return 1;
            return value % 2 == 0 ? value + 1 : value;
        }
    }
}

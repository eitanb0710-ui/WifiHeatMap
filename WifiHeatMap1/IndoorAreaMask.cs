using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace WifiHeatMap1
{
    internal sealed class IndoorAreaMask
    {
        private const int Size = 512;
        public string DetectionMode { get; }
        private readonly bool[] indoor;
        private readonly bool[] manualWalls;
        private readonly double width, height;
        private readonly int imageWidth, imageHeight, offsetX, offsetY;

        private IndoorAreaMask(bool[] mask, double w, double h,
            int iw, int ih, int ox, int oy, string detectionMode, bool[]? hardWalls = null)
        {
            indoor = mask; width = w; height = h;
            manualWalls = hardWalls ?? new bool[Size * Size];
            DetectionMode = detectionMode;
            imageWidth = iw; imageHeight = ih; offsetX = ox; offsetY = oy;
        }

        public bool Contains(Point p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= width || p.Y >= height)
                return false;
            int x = offsetX + Math.Min(imageWidth - 1, (int)(p.X / width * imageWidth));
            int y = offsetY + Math.Min(imageHeight - 1, (int)(p.Y / height * imageHeight));
            return indoor[y * Size + x];
        }

        public BitmapSource Preview()
        {
            byte[] pixels = new byte[imageWidth * imageHeight * 4];
            for (int y=0; y<imageHeight; y++)
                for (int x=0; x<imageWidth; x++)
                {
                    bool inside = indoor[(y+offsetY)*Size+x+offsetX];
                    int i=(y*imageWidth+x)*4;
                    pixels[i+1]=inside ? (byte)220 : (byte)0;
                    pixels[i+2]=inside ? (byte)0 : (byte)230;
                    pixels[i+3]=100;
                }
            var bitmap=BitmapSource.Create(imageWidth,imageHeight,96,96,PixelFormats.Bgra32,null,pixels,imageWidth*4);
            bitmap.Freeze();
            return bitmap;
        }

        // Available on a clean clone without downloading an unverified model.
        private static IndoorAreaMask DetectClassical(BitmapSource image, double width, double height,
            IReadOnlyList<WallSegment> walls)
        {
            var classical = ClassicalIndoorAreaMask.Detect(image, width, height, walls);
            double scale = Size / (double)Math.Max(image.PixelWidth, image.PixelHeight);
            int iw = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
            int ih = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
            int ox = (Size - iw) / 2, oy = (Size - ih) / 2;
            var mask = new bool[Size * Size];
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                    mask[(y+oy)*Size+x+ox] = classical.Contains(
                        new Point((x+0.5)*width/iw,(y+0.5)*height/ih));
            var hardWalls = RasterizeWalls(walls,width,height,iw,ih,ox,oy);
            for (int i=0;i<mask.Length;i++) if(hardWalls[i]) mask[i]=false;
            return new IndoorAreaMask(mask,width,height,iw,ih,ox,oy,
                "Classical fallback (AI model missing; verify outdoor areas)", hardWalls);
        }

        public static IndoorAreaMask Detect(BitmapSource image,
            double width, double height, IReadOnlyList<WallSegment> walls)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Models", "floorplan_ai.onnx");
            if (!File.Exists(path))
                return DetectClassical(image, width, height, walls);

            // Preserve aspect ratio; pad unused pixels with white.
            double scale = Size / (double)Math.Max(image.PixelWidth, image.PixelHeight);
            int iw = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
            int ih = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
            var resized = new TransformedBitmap(image,
                new ScaleTransform((double)iw / image.PixelWidth, (double)ih / image.PixelHeight));
            var rgb = new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0);
            iw = rgb.PixelWidth; ih = rgb.PixelHeight;
            int ox = (Size - iw) / 2, oy = (Size - ih) / 2;
            byte[] pixels = new byte[iw * ih * 4];
            rgb.CopyPixels(pixels, iw * 4, 0);
            var input = new DenseTensor<float>(new[] {1, 3, Size, Size});
            input.Buffer.Span.Fill(1f);
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                {
                    int i = (y * iw + x) * 4;
                    float alpha = pixels[i+3] / 255f;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        float value = pixels[i+2-ch] * alpha + 255f * (1-alpha);
                        input[0,ch,y+oy,x+ox] = 2f * value / 255f - 1f;
                    }
                }

            using var session = new InferenceSession(path);
            using var outputs = session.Run(new[] { NamedOnnxValue.CreateFromTensor("image", input) });
            var logits = outputs.First(v => v.Name == "segmentation").AsTensor<float>();
            if (!logits.Dimensions.SequenceEqual(new int[] {1,44,Size,Size}))
                throw new InvalidOperationException("Unexpected floor plan model output dimensions.");

            // Group probabilities across all interior room classes. A good room
            // can have uncertain kitchen/living/bedroom subtype, but still a
            // high combined probability of belonging inside the building.
            bool[] mask = new bool[Size * Size];
            bool[] barriers = new bool[Size * Size];
            bool[] hardWalls = RasterizeWalls(walls,width,height,iw,ih,ox,oy);
            Span<float> roomLogits = stackalloc float[12];
            for (int y = oy; y < oy + ih; y++)
                for (int x = ox; x < ox + iw; x++)
                {
                    for (int k=0;k<12;k++) roomLogits[k]=logits[0,21+k,y,x];
                    var evidence=RoomMaskRefinement.GroupProbabilities(roomLogits);
                    int i=y*Size+x;
                    barriers[i]=RoomMaskRefinement.IsBarrier(evidence) || hardWalls[i];
                    mask[i]=RoomMaskRefinement.IsIndoor(evidence) && !hardWalls[i];
                }

            bool ocrAvailable = OutdoorLabelRecognition.Refine(image, mask, barriers, iw, ih, ox, oy, Size);
            // An empty automatic mask can still be repaired in the preview. The
            // optimizer already rejects zero indoor receiver points.
            return new IndoorAreaMask(mask,width,height,iw,ih,ox,oy,
                ocrAvailable ? "Neural network + property coverage labels" : "Neural network + coverage gap repair (English OCR unavailable)", hardWalls);
        }

        private static bool[] RasterizeWalls(IReadOnlyList<WallSegment> walls,
            double width,double height,int iw,int ih,int ox,int oy)
        {
            var result=new bool[Size*Size];
            foreach (var wall in walls)
            {
                double x1 = ox + wall.Start.X / width * iw;
                double y1 = oy + wall.Start.Y / height * ih;
                double x2 = ox + wall.End.X / width * iw;
                double y2 = oy + wall.End.Y / height * ih;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x2-x1), Math.Abs(y2-y1))));
                for (int i = 0; i <= steps; i++)
                {
                    int x = (int)Math.Round(x1+(x2-x1)*i/steps);
                    int y = (int)Math.Round(y1+(y2-y1)*i/steps);
                    for (int dy=-1;dy<=1;dy++)
                        for (int dx=-1;dx<=1;dx++)
                            if (x+dx>=0 && x+dx<Size && y+dy>=0 && y+dy<Size)
                                {
                                    result[(y+dy)*Size+x+dx]=true;
                                }
                }
            }
            return result;
        }

        // The preview editor creates a new mask; the approved snapshot is then
        // safe to pass to the optimizer's background task. Manual wall strokes
        // always remain excluded, even when an inclusion polygon overlaps them.
        internal IndoorAreaMask WithPolygon(IReadOnlyList<Point> polygon, bool include)
        {
            if (polygon.Count<3) throw new ArgumentException("Choose at least three corners.");
            var corrected=(bool[])indoor.Clone();
            for (int y=0;y<imageHeight;y++)
                for (int x=0;x<imageWidth;x++)
                {
                    double px=(x+0.5)*width/imageWidth,py=(y+0.5)*height/imageHeight;
                    bool inside=false;
                    for(int i=0,j=polygon.Count-1;i<polygon.Count;j=i++)
                    {
                        Point a=polygon[i],b=polygon[j];
                        if ((a.Y>py)!=(b.Y>py) &&
                            px<(b.X-a.X)*(py-a.Y)/(b.Y-a.Y)+a.X) inside=!inside;
                    }
                    int cell=(y+offsetY)*Size+x+offsetX;
                    if (inside) corrected[cell]=include && !manualWalls[cell];
                }
            return new IndoorAreaMask(corrected,width,height,imageWidth,imageHeight,
                offsetX,offsetY, DetectionMode.Contains("manual correction") ? DetectionMode :
                DetectionMode+" + manual correction",manualWalls);
        }
    }
}

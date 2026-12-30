using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace WifiHeatMap1
{
    internal static class OutdoorLabelRecognition
    {
        private static readonly HashSet<string> AmenityLabels = new(StringComparer.OrdinalIgnoreCase)
        { "TERRACE", "BALCONY", "PATIO", "COURTYARD", "PORCH", "DECK", "VERANDA" };

        private static readonly HashSet<string> ExcludedLabels = new(StringComparer.OrdinalIgnoreCase)
        { "ROAD", "STREET", "SIDEWALK", "EXTERIOR", "LANDSCAPING" };

        private static readonly HashSet<string> IndoorLabels = new(StringComparer.OrdinalIgnoreCase)
        { "LIVING", "DINING", "KITCHEN", "BEDROOM", "BATH", "BATHROOM", "HALL", "LAUNDRY",
          "GARAGE", "GYM", "CELLAR", "OFFICE", "STUDY", "TOILET", "WC", "PANTRY", "CLOSET",
          "STORAGE", "CORRIDOR" };

        public static bool Refine(BitmapSource image, bool[] mask, bool[] walls,
            int iw, int ih, int ox, int oy, int size)
        {
            var engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"));
            if (engine == null)
            {
                RoomMaskRefinement.CompleteCoverage(mask,walls,size,ox,oy,iw,ih,Array.Empty<RoomMaskRefinement.LabelSeed>());
                return false;
            }

            double scale = Math.Min(2.0, OcrEngine.MaxImageDimension /
                (double)Math.Max(image.PixelWidth, image.PixelHeight));
            var resized = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            var converted = new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0);
            int w=converted.PixelWidth, h=converted.PixelHeight;
            byte[] bytes=new byte[w*h*4];
            converted.CopyPixels(bytes,w*4,0);
            using var writer=new DataWriter();
            writer.WriteBytes(bytes);
            using var bitmap=new SoftwareBitmap(BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore);
            bitmap.CopyFromBuffer(writer.DetachBuffer());
            var result=engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();

            var labels=new List<RoomMaskRefinement.LabelSeed>();
            foreach(var line in result.Lines)
            {
                foreach(var word in line.Words)
                {
                    string label=word.Text.Trim('.',',',':',';','(',')');
                    bool amenity=AmenityLabels.Contains(label), indoor=IndoorLabels.Contains(label);
                    bool excluded=ExcludedLabels.Contains(label);
                    if(!amenity && !indoor && !excluded) continue;
                    var rect=word.BoundingRect;
                    int sx=ox+(int)((rect.X+rect.Width/2)/w*iw);
                    int sy=oy+(int)((rect.Y+rect.Height/2)/h*ih);
                    if(sx>=ox && sx<ox+iw && sy>=oy && sy<oy+ih)
                        labels.Add(new RoomMaskRefinement.LabelSeed(sx,sy,indoor || amenity,amenity));
                }
            }
            var excludedMask=new bool[mask.Length];
            RoomMaskRefinement.ReconcileLabels(mask,walls,size,ox,oy,iw,ih,labels,excludedMask);
            RoomMaskRefinement.CompleteCoverage(mask,walls,size,ox,oy,iw,ih,labels,excludedMask);
            return true;
        }
    }
}

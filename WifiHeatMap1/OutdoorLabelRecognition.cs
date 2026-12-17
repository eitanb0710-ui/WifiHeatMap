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
        private static readonly HashSet<string> Labels = new(StringComparer.OrdinalIgnoreCase)
        { "TERRACE", "BALCONY", "PATIO", "GARDEN", "COURTYARD", "PORCH", "DECK", "OUTDOOR" };

        public static void Exclude(BitmapSource image, bool[] mask, bool[] walls,
            int iw, int ih, int ox, int oy, int size)
        {
            var engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"));
            if (engine == null)
                throw new InvalidOperationException("Install English (United States) OCR language support in Windows Settings.");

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

            // Close small gaps in detected and manually drawn wall boundaries.
            bool[] blocked=(bool[])walls.Clone();
            for(int y=1;y<size-1;y++)
                for(int x=1;x<size-1;x++)
                    if(walls[y*size+x])
                        for(int dy=-1;dy<=1;dy++)
                            for(int dx=-1;dx<=1;dx++)
                                blocked[(y+dy)*size+x+dx]=true;

            foreach(var word in result.Lines.SelectMany(line=>line.Words))
            {
                string label=word.Text.Trim('.',',',':',';','(',')');
                if(!Labels.Contains(label)) continue;
                var rect=word.BoundingRect;
                int sx=ox+(int)((rect.X+rect.Width/2)/w*iw);
                int sy=oy+(int)((rect.Y+rect.Height/2)/h*ih);
                if(sx<ox || sx>=ox+iw || sy<oy || sy>=oy+ih) continue;
                int seed=sy*size+sx;
                if(blocked[seed]) continue;
                var queue=new Queue<int>();
                var region=new HashSet<int>();
                queue.Enqueue(seed); region.Add(seed);
                void Add(int x,int y)
                {
                    if(x<ox || x>=ox+iw || y<oy || y>=oy+ih) return;
                    int i=y*size+x;
                    if(!blocked[i] && region.Add(i)) queue.Enqueue(i);
                }
                while(queue.Count>0)
                {
                    int i=queue.Dequeue(),x=i%size,y=i/size;
                    Add(x-1,y); Add(x+1,y); Add(x,y-1); Add(x,y+1);
                }
                // Do not silently remove the whole house when boundaries leak.
                int indoorCount=mask.Count(v=>v);
                int removed=region.Count(i=>mask[i]);
                if(removed>0 && removed>=indoorCount*0.65)
                    throw new InvalidOperationException("Outdoor label "+label+
                        " is connected to too much indoor space. Close the separating wall boundary and retry.");
                foreach(int i in region) mask[i]=false;
            }
        }
    }
}

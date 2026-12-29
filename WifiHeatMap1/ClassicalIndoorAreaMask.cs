using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WifiHeatMap1
{
    // Classical image segmentation: flood-fill the exterior of enclosed rooms.
    internal sealed class ClassicalIndoorAreaMask
    {
        private readonly bool[] indoor;
        private readonly int columns, rows;
        private readonly double width, height;

        private ClassicalIndoorAreaMask(bool[] mask, int c, int r, double w, double h)
        {
            indoor = mask; columns = c; rows = r; width = w; height = h;
        }

        public bool Contains(Point p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= width || p.Y >= height)
                return false;
            return indoor[(int)(p.Y / height * rows) * columns +
                (int)(p.X / width * columns)];
        }

        public static ClassicalIndoorAreaMask Detect(BitmapSource image,
            double width, double height, IReadOnlyList<WallSegment> walls)
        {
            int c = Math.Max(1, (int)Math.Round(480 * width / Math.Max(width, height)));
            int r = Math.Max(1, (int)Math.Round(480 * height / Math.Max(width, height)));
            var resized = new TransformedBitmap(image,
                new ScaleTransform((double)c / image.PixelWidth, (double)r / image.PixelHeight));
            var gray = new FormatConvertedBitmap(resized, PixelFormats.Gray8, null, 0);
            c = gray.PixelWidth; r = gray.PixelHeight;
            byte[] pixels = new byte[c * r];
            gray.CopyPixels(pixels, c, 0);

            bool[] drawn = new bool[c * r];
            foreach (var wall in walls)
            {
                double x1 = wall.Start.X / width * c, y1 = wall.Start.Y / height * r;
                double x2 = wall.End.X / width * c, y2 = wall.End.Y / height * r;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x2-x1), Math.Abs(y2-y1))));
                for (int i = 0; i <= steps; i++)
                {
                    int x = Math.Clamp((int)Math.Round(x1 + (x2-x1)*i/steps), 0, c-1);
                    int y = Math.Clamp((int)Math.Round(y1 + (y2-y1)*i/steps), 0, r-1);
                    drawn[y*c+x] = true;
                }
            }

            bool[] Segment(bool[] barriers)
            {
                // Thicken boundaries slightly to close small raster gaps.
                bool[] blocked = (bool[])barriers.Clone();
                for (int y=0; y<r; y++)
                    for (int x=0; x<c; x++)
                        if (barriers[y*c+x])
                            for (int dy=-1; dy<=1; dy++)
                                for (int dx=-1; dx<=1; dx++)
                                    if (x+dx>=0 && x+dx<c && y+dy>=0 && y+dy<r)
                                        blocked[(y+dy)*c+x+dx]=true;

                bool[] visited = new bool[c*r];
                bool[] mask = new bool[c*r];
                var queue = new Queue<int>();
                void Enqueue(int x, int y)
                {
                    if (x<0 || x>=c || y<0 || y>=r) return;
                    int i=y*c+x;
                    if (visited[i] || blocked[i]) return;
                    visited[i]=true; queue.Enqueue(i);
                }
                void Drain(List<int>? component)
                {
                    while(queue.Count>0)
                    {
                        int i=queue.Dequeue(), x=i%c, y=i/c;
                        component?.Add(i);
                        Enqueue(x-1,y); Enqueue(x+1,y);
                        Enqueue(x,y-1); Enqueue(x,y+1);
                    }
                }
                for(int x=0;x<c;x++){Enqueue(x,0);Enqueue(x,r-1);}
                for(int y=0;y<r;y++){Enqueue(0,y);Enqueue(c-1,y);}
                Drain(null);
                int minimum = Math.Max(12,c*r/1000);
                for(int i=0;i<visited.Length;i++)
                {
                    if(visited[i] || blocked[i]) continue;
                    var component=new List<int>();
                    Enqueue(i%c,i/c); Drain(component);
                    if(component.Count>=minimum)
                        foreach(int cell in component) mask[cell]=true;
                }
                return mask;
            }

            // Use image outlines and user-drawn walls together.
            bool[] combined = (bool[])drawn.Clone();
            for(int i=0;i<pixels.Length;i++) combined[i] |= pixels[i] < 145;
            bool[] result = Segment(combined);
            int count = Array.FindAll(result, value => value).Length;
            if(count < Math.Max(12,c*r/100))
                throw new InvalidOperationException(
                    "No enclosed indoor area detected. Close exterior wall gaps or trace the house boundary.");
            return new ClassicalIndoorAreaMask(result,c,r,width,height);
        }
    }
}

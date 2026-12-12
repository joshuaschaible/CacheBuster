using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class Logo
{
    static byte[] Draw(int size)
    {
        using (var image = new Bitmap(size,size))
        using (var g = Graphics.FromImage(image))
        using (var stream = new MemoryStream())
        {
            g.ScaleTransform(size / 64f, size / 64f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new GraphicsPath())
            {
                p.AddArc(1,1,26,26,180,90); p.AddArc(37,1,26,26,270,90);
                p.AddArc(37,37,26,26,0,90); p.AddArc(1,37,26,26,90,90); p.CloseFigure();
                using (var bg = new SolidBrush(Color.FromArgb(15,26,37))) g.FillPath(bg,p);
            }
            for(int i = 2; i >= 0; i--)
            {
                int y = 10 + 11*i;
                using(var brush = new SolidBrush(ColorTranslator.FromHtml(new []{"#7AFFDA","#32DDB9","#149C9F"}[i])))
                {
                    Point[] layer = {new Point(32,y),new Point(55,y+11),new Point(32,y+22),new Point(9,y+11)};
                    g.FillPolygon(brush,layer);
                    using(var outline = new Pen(Color.FromArgb(15,26,37),2)) g.DrawPolygon(outline,layer);
                }
            }
            image.Save(stream,ImageFormat.Png);
            return stream.ToArray();
        }
    }
    public static void Main(string[] args)
    {
        int[] sizes = {16,24,32,48,64,128,256};
        using (var file = new BinaryWriter(File.Create(args[0])))
        {
            file.Write((short)0); file.Write((short)1); file.Write((short)sizes.Length);
            int offset = 6 + 16*sizes.Length;
            var frames = Array.ConvertAll(sizes, Draw);
            for(int i=0;i<sizes.Length;i++)
            {
                file.Write((byte)sizes[i]); file.Write((byte)sizes[i]); file.Write((short)0);
                file.Write((short)1); file.Write((short)32);
                file.Write(frames[i].Length); file.Write(offset);
                offset += frames[i].Length;
            }
            foreach(var frame in frames) file.Write(frame);
        }
    }
}

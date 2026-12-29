using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace L4D2Desk
{
    // Optional build-time generator. Same original path as the mark in Shell.xaml.
    public static class Icon
    {
        static byte[] Draw(int size)
        {
            var drawing=new DrawingVisual();
            using(var g=drawing.RenderOpen())
            {
                double scale=size/40.0;
                g.PushTransform(new ScaleTransform(scale,scale));
                g.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(255,191,88)),null,new Rect(0,0,40,40),10,10);
                g.PushTransform(new TranslateTransform(7,6.5));
                g.DrawGeometry(new SolidColorBrush(Color.FromRgb(32,24,4)),null,Geometry.Parse("M 12,1 L 18,1 8,16 15,16 17,9 22,9 21,16 25,16 24,21 20,21 19,26 13,26 14,21 0,21 1,17 Z M 4,1 L 8,1 2,10 0,10 Z"));
                g.Pop();g.Pop();
            }
            var pixels=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
            pixels.Render(drawing);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(pixels));
            using(var m=new MemoryStream()){encoder.Save(m);return m.ToArray();}
        }
        [STAThread]
        static void Main(string[] args)
        {
            var sizes=new[]{16,20,24,32,40,48,64,96,128,256};
            var images=sizes.Select(Draw).ToArray();
            using(var w=new BinaryWriter(File.Open(args.Single(),FileMode.CreateNew,FileAccess.Write,FileShare.None)))
            {
                w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)images.Length);
                int offset=6+images.Length*16;
                for(int i=0;i<sizes.Length;i++)
                {
                    w.Write((byte)(sizes[i]%256));w.Write((byte)(sizes[i]%256));w.Write((ushort)0);
                    w.Write((ushort)1);w.Write((ushort)32);w.Write(images[i].Length);w.Write(offset);offset+=images[i].Length;
                }
                foreach(var picture in images)w.Write(picture);
            }
        }
    }
}

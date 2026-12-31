using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
class Icons {
    static Color C(int hex){return Color.FromArgb(unchecked((int)0xff000000)|hex);}
    static GraphicsPath Rounded(float x,float y,float w,float h,float r){
        GraphicsPath p=new GraphicsPath();p.AddArc(x,y,r*2,r*2,180,90);
        p.AddArc(x+w-r*2,y,r*2,r*2,270,90);p.AddArc(x+w-r*2,y+h-r*2,r*2,r*2,0,90);
        p.AddArc(x,y+h-r*2,r*2,r*2,90,90);p.CloseFigure();return p;
    }
    static Bitmap Make(int n,bool live) {
        var bmp=new Bitmap(n,n);
        using(var g=Graphics.FromImage(bmp)) {
            g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.ScaleTransform(n/128f,n/128f);
            bool tiny=n<=24;
            var border=C(0x183460);
            var shade=new LinearGradientBrush(new Point(48,86),new Point(48,112),C(0x284880),C(0x87B9EB));
            g.FillPolygon(shade,new Point[]{new Point(51,84),new Point(75,84),new Point(79,108),new Point(47,108)});
            g.FillPath(new SolidBrush(C(0x355D94)),Rounded(29,105,68,tiny?11:8,4));
            var frame=Rounded(3,14,119,81,9);
            g.DrawPath(new Pen(Color.FromArgb(215,255,255,255),tiny?6:3),frame);
            g.FillPath(new LinearGradientBrush(new Point(10,9),new Point(95,95),C(0x477EB4),C(0x132E66)),frame);
            var area=Rounded(9,20,107,68,4);
            g.SetClip(area);
            g.FillPath(new LinearGradientBrush(new Point(30,14),new Point(88,90),C(0x55E1FF),C(0x1650D4)),area);
            if(!tiny) {
                var wave=new GraphicsPath();
                wave.AddBezier(0,80,51,82,63,19,129,26);wave.AddLine(129,26,128,100);wave.AddLine(128,100,0,100);wave.CloseFigure();
                g.FillPath(new LinearGradientBrush(new Point(0,28),new Point(80,92),C(0x90F4EB),C(0x0081F2)),wave);
                var front=new GraphicsPath();
                front.AddBezier(6,102,64,93,79,40,132,47);front.AddLine(132,47,130,100);front.CloseFigure();
                g.FillPath(new LinearGradientBrush(new Point(70,34),new Point(80,94),C(0x03B4FF),C(0x0942BF)),front);
            }
            g.ResetClip();
            var x=new GraphicsPath();
            if(live) {
                x.AddPolygon(new Point[]{new Point(91,48),new Point(119,48),new Point(101,76),new Point(124,76),new Point(79,124),new Point(88,91),new Point(68,91)});
                using(var pen=new Pen(border, tiny?9:6)){pen.LineJoin=LineJoin.Round;g.DrawPath(pen,x);}
                g.FillPath(new LinearGradientBrush(new Point(95,55),new Point(110,120),C(0xFFEF80),C(0xFF9600)),x);
            } else {
                g.FillEllipse(new SolidBrush(border),72,62,54,54);
                g.FillEllipse(new SolidBrush(Color.White),77,67,44,44);
                if (!tiny) {
                    var pen=new Pen(C(0x1763C5),5);pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;
                    g.DrawLine(pen,99,76,99,90);g.DrawLine(pen,99,90,108,96);
                } else g.FillEllipse(new SolidBrush(C(0x274F89)),89,79,20,20);
            }
        }
        return bmp;
    }
    static void Main(){
        foreach(bool live in new[]{false,true}){
            int[] sizes={16,20,24,32,40,48,64,96,128,256};
            string name=live?"live":"app";
            using(var writer=new BinaryWriter(File.Create(name+".ico"))) using(var body=new MemoryStream()) {
                writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)sizes.Length);
                foreach(int size in sizes) using(var b=Make(size,live)) using(var temp=new MemoryStream()) {
                    b.Save(temp,ImageFormat.Png);
                    if(size==128)File.WriteAllBytes(name+".png",temp.ToArray());
                    writer.Write((byte)size);writer.Write((byte)size);writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)32);
                    writer.Write((uint)temp.Length);writer.Write((uint)(6+16*sizes.Length+body.Length));temp.WriteTo(body);
                }
                body.WriteTo(writer.BaseStream);
            }
        }
    }
}

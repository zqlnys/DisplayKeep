using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using D=System.Drawing;
using G=System.Drawing.Drawing2D;
class Proof {
  static D.Color ColorOf(Color c) { return D.Color.FromArgb(c.A,c.R,c.G,c.B); }
  static D.PointF PointOf(Point p){return new D.PointF((float)p.X,(float)p.Y);}
  static D.Brush BrushOf(Brush b,Rect size) {
    SolidColorBrush solid=b as SolidColorBrush;
    if (solid!=null) return new D.SolidBrush(ColorOf(solid.Color));
    LinearGradientBrush gr=b as LinearGradientBrush;
    if (gr!=null) {
      Point p=gr.StartPoint,q=gr.EndPoint;
      if (gr.MappingMode==BrushMappingMode.RelativeToBoundingBox) {
        p=new Point(size.X+p.X*size.Width,size.Y+p.Y*size.Height);
        q=new Point(size.X+q.X*size.Width,size.Y+q.Y*size.Height);
      }
      var start=ColorOf(gr.GradientStops.First().Color);
      var end=ColorOf(gr.GradientStops.Last().Color);
      if (p==q) return new D.SolidBrush(start);
      var brush=new G.LinearGradientBrush(PointOf(p),PointOf(q),start,end);
      brush.WrapMode=G.WrapMode.TileFlipXY;
      return brush;
    }
    return new D.SolidBrush(D.Color.Transparent);
  }
  static G.GraphicsPath Shape(Geometry geo) {
    var path=geo.GetFlattenedPathGeometry(.07,ToleranceType.Absolute);
    var dst=new G.GraphicsPath(path.FillRule==FillRule.Nonzero? G.FillMode.Winding:G.FillMode.Alternate);
    foreach (var f in path.Figures) {
      dst.StartFigure(); D.PointF prev=PointOf(f.StartPoint);
      foreach(var seg in f.Segments) {
        if(seg is PolyLineSegment)foreach(var p in ((PolyLineSegment)seg).Points) {var next=PointOf(p);dst.AddLine(prev,next);prev=next;}
        else if(seg is LineSegment){var next=PointOf(((LineSegment)seg).Point);dst.AddLine(prev,next);prev=next;}
      }
      if(f.IsClosed)dst.CloseFigure();
    }
    if (path.Transform!=null && !path.Transform.Value.IsIdentity) dst.Transform(MatrixOf(path.Transform));
    return dst;
  }
  static G.Matrix MatrixOf(Transform t) {
    Matrix m=t.Value;return new G.Matrix((float)m.M11,(float)m.M12,(float)m.M21,(float)m.M22,(float)m.OffsetX,(float)m.OffsetY);
  }
  static void Draw(D.Graphics g,Drawing d) {
    if (d==null)return;
    var img=d as ImageDrawing;
    if(img!=null && img.ImageSource is System.Windows.Media.Imaging.BitmapSource) {
       var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
       enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create((System.Windows.Media.Imaging.BitmapSource)img.ImageSource));
       using(var ms=new MemoryStream()){
         enc.Save(ms);ms.Position=0;
         using(var bitmap=D.Image.FromStream(ms)){
           g.InterpolationMode=G.InterpolationMode.HighQualityBicubic;
           g.DrawImage(bitmap,new D.RectangleF((float)img.Rect.X,(float)img.Rect.Y,(float)img.Rect.Width,(float)img.Rect.Height));
         }
       }
       return;
    }
    var group=d as DrawingGroup;
    if(group!=null) {
      if(group.Opacity==0)return;
      var before=g.Save();
      if(group.Transform!=null)g.MultiplyTransform(MatrixOf(group.Transform));
      if(group.ClipGeometry!=null)g.SetClip(Shape(group.ClipGeometry),G.CombineMode.Intersect);
      foreach(var item in group.Children) Draw(g,item);
      g.Restore(before);return;
    }
    var glyphs=d as GlyphRunDrawing;
    if(glyphs!=null) {
      using(var path=Shape(glyphs.GlyphRun.BuildGeometry()))
      using(var b=BrushOf(glyphs.ForegroundBrush,d.Bounds))g.FillPath(b,path);
      return;
    }
    var item2=d as GeometryDrawing;
    if(item2!=null && item2.Geometry!=null) {
      using(var path=Shape(item2.Geometry)) {
        if(item2.Brush!=null)using(var b=BrushOf(item2.Brush,item2.Bounds))g.FillPath(b,path);
        if(item2.Pen!=null && item2.Pen.Brush!=null && item2.Pen.Thickness>0)using(var p=new D.Pen(BrushOf(item2.Pen.Brush,item2.Bounds),(float)item2.Pen.Thickness)) {
          p.LineJoin=G.LineJoin.Round; g.DrawPath(p,path);
        }
      }
    }
  }
  static void Walk(D.Graphics g,Visual v) {
    var save=g.Save();
    if(VisualTreeHelper.GetOpacity(v)>0) {
      var delta=VisualTreeHelper.GetOffset(v);
      g.TranslateTransform((float)delta.X,(float)delta.Y);
      var trans=VisualTreeHelper.GetTransform(v);
      if(trans!=null) g.MultiplyTransform(MatrixOf(trans));
      var clip=VisualTreeHelper.GetClip(v);
      if(clip!=null)g.SetClip(Shape(clip),G.CombineMode.Intersect);
      Draw(g,VisualTreeHelper.GetDrawing(v));
      for(int i=0;i<VisualTreeHelper.GetChildrenCount(v);i++) {
        var child=VisualTreeHelper.GetChild(v,i) as Visual;
        if(child!=null) Walk(g,child);
      }
    }
    g.Restore(save);
  }
  public static void Render(Visual v,int width,int height,string path) {
    using(var bmp=new D.Bitmap(width*2,height*2)) {
      using(var g=D.Graphics.FromImage(bmp)){g.SmoothingMode=G.SmoothingMode.AntiAlias;g.ScaleTransform(2,2);Walk(g,v);}
      bmp.Save(path,D.Imaging.ImageFormat.Png);
    }
  }
}

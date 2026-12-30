using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Aragonite {
    // A native WPF model built from the player's own PNG texture; no web renderer.
    internal sealed class SkinView {
        readonly Viewport3D viewport;
        readonly ModelVisual3D figure=new ModelVisual3D();
        readonly AxisAngleRotation3D rotation=new AxisAngleRotation3D(new Vector3D(0,1,0),-24);
        Point last; bool dragging; readonly double framing;
        internal SkinView(Viewport3D target, double framing = 43) {
            this.framing=framing;
            viewport=target;
            var camera=new OrthographicCamera(new Point3D(0,22,66),new Vector3D(0,-6,-66),new Vector3D(0,1,0),42);
            viewport.Camera=camera;
            viewport.SizeChanged+=(sender,eventArgs)=>{if(viewport.ActualHeight>1&&viewport.ActualWidth>1)camera.Width=Math.Max(24,this.framing*viewport.ActualWidth/viewport.ActualHeight);};
            var lights=new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(180,180,185)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(180,175,195),new Vector3D(-1,-1,-2)));
            viewport.Children.Add(new ModelVisual3D{Content=lights});
            figure.Transform=new RotateTransform3D(rotation,new Point3D(0,16,0));
            viewport.Children.Add(figure);
            viewport.Cursor=Cursors.SizeWE;
            viewport.MouseLeftButtonDown+=(s,e)=>{last=e.GetPosition(viewport);dragging=true;viewport.CaptureMouse();e.Handled=true;};
            viewport.MouseMove+=(s,e)=>{if(!dragging)return;var p=e.GetPosition(viewport);Rotate((p.X-last.X)*1.3);last=p;};
            viewport.MouseLeftButtonUp+=(s,e)=>{dragging=false;viewport.ReleaseMouseCapture();};
            viewport.LostMouseCapture+=(s,e)=>{dragging=false;};
            Show(DefaultSkin(),false);
        }
        internal void Rotate(double amount) { rotation.Angle=(rotation.Angle+amount)%360; }
        internal void Reset() { rotation.Angle=-24; }
        internal static BitmapSource Decode(byte[] bytes) {
            if(bytes==null||bytes.Length<24||bytes.Length>1024*1024 || bytes[0]!=137||bytes[1]!=80||bytes[2]!=78||bytes[3]!=71||bytes[4]!=13||bytes[5]!=10||bytes[6]!=26||bytes[7]!=10)
                throw new IOException("Sélectionne un fichier PNG de skin (64 × 64 ou 64 × 32).");
            int width=(bytes[16]<<24)|(bytes[17]<<16)|(bytes[18]<<8)|bytes[19],height=(bytes[20]<<24)|(bytes[21]<<16)|(bytes[22]<<8)|bytes[23];
            if(width!=64 || (height!=32 && height!=64))throw new IOException("Le skin doit mesurer 64 × 64 ou 64 × 32 pixels.");
            using(var stream=new MemoryStream(bytes)) {
                var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var frame=decoder.Frames[0];if(frame.PixelWidth!=width||frame.PixelHeight!=height)throw new IOException("Image PNG invalide.");
                var result=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);result.Freeze();return result;
            }
        }
        internal static byte[] ReadLocal(string path) {
            var info=new FileInfo(path);if(info.Length>1024*1024)throw new IOException("Le fichier dépasse 1 Mo.");
            return File.ReadAllBytes(path);
        }
        // Original purple crystal explorer, displayed only as a demonstration.
        internal static BitmapSource DefaultSkin() {
            byte[] data=new byte[64*64*4];var rnd=new Random(478);
            Paint(data,0,0,32,16,Color.FromRgb(64,49,94),rnd);
            Paint(data,8,8,8,8,Color.FromRgb(171,141,219),rnd);
            Paint(data,8,8,8,2,Color.FromRgb(53,38,86),rnd);
            Paint(data,9,11,2,1,Color.FromRgb(231,222,255),rnd);Paint(data,13,11,2,1,Color.FromRgb(231,222,255),rnd);
            Paint(data,10,11,1,1,Color.FromRgb(89,56,186),rnd);Paint(data,14,11,1,1,Color.FromRgb(89,56,186),rnd);
            Paint(data,20,16,24,16,Color.FromRgb(67,48,113),rnd);
            Paint(data,21,20,6,2,Color.FromRgb(184,159,247),rnd);Paint(data,22,22,4,3,Color.FromRgb(125,94,215),rnd);Paint(data,23,25,2,2,Color.FromRgb(211,194,255),rnd);
            Paint(data,0,16,16,16,Color.FromRgb(36,39,62),rnd);Paint(data,0,28,16,4,Color.FromRgb(83,69,123),rnd);
            Paint(data,40,16,16,16,Color.FromRgb(83,62,136),rnd);Paint(data,40,28,16,4,Color.FromRgb(171,141,219),rnd);
            Paint(data,16,48,16,16,Color.FromRgb(36,39,62),rnd);Paint(data,16,60,16,4,Color.FromRgb(83,69,123),rnd);
            Paint(data,32,48,16,16,Color.FromRgb(83,62,136),rnd);Paint(data,32,60,16,4,Color.FromRgb(171,141,219),rnd);
            var result=BitmapSource.Create(64,64,96,96,PixelFormats.Bgra32,null,data,256);result.Freeze();return result;
        }
        static void Paint(byte[] data,int x,int y,int w,int h,Color c,Random rand) {
            for(int j=y;j<y+h;j++)for(int i=x;i<x+w;i++){int p=(j*64+i)*4,n=rand.Next(-7,8);data[p]=(byte)Math.Max(0,Math.Min(255,c.B+n));data[p+1]=(byte)Math.Max(0,Math.Min(255,c.G+n));data[p+2]=(byte)Math.Max(0,Math.Min(255,c.R+n));data[p+3]=255;}
        }
        internal void Show(BitmapSource source,bool slim) {
            if(source==null)source=DefaultSkin();
            bool legacy=source.PixelHeight==32;slim=slim&&!legacy;
            var model=new Model3DGroup();
            // Front is positive Z; the texture layout follows the Java skin file format.
            Box(model,source,0,28,0,8,8,8,0,0,8,8,8,false,0);
            Box(model,source,0,18,0,8,12,4,16,16,8,12,4,false,0);
            int arm=slim?3:4;double armX=4+arm/2.0;
            Box(model,source,-armX,18,0,arm,12,4,40,16,arm,12,4,false,0);
            Box(model,source,armX,18,0,arm,12,4,legacy?40:32,legacy?16:48,arm,12,4,legacy,0);
            Box(model,source,-2,6,0,4,12,4,0,16,4,12,4,false,0);
            Box(model,source,2,6,0,4,12,4,legacy?0:16,legacy?16:48,4,12,4,legacy,0);
            Box(model,source,0,28,0,8,8,8,32,0,8,8,8,false,.45);
            if(!legacy) {
                Box(model,source,0,18,0,8,12,4,16,32,8,12,4,false,.24);
                Box(model,source,-armX,18,0,arm,12,4,40,32,arm,12,4,false,.24);
                Box(model,source,armX,18,0,arm,12,4,48,48,arm,12,4,false,.24);
                Box(model,source,-2,6,0,4,12,4,0,32,4,12,4,false,.24);
                Box(model,source,2,6,0,4,12,4,0,48,4,12,4,false,.24);
            }
            figure.Content=model;
        }
        static void Box(Model3DGroup g,BitmapSource src,double cx,double cy,double cz,double w,double h,double d,int u,int v,int tw,int th,int td,bool mirror,double inflate) {
            double l=cx-w/2-inflate,r=cx+w/2+inflate,b=cy-h/2-inflate,t=cy+h/2+inflate,z=cz+d/2+inflate,k=cz-d/2-inflate;
            Point3D flt=new Point3D(l,t,z),frt=new Point3D(r,t,z),flb=new Point3D(l,b,z),frb=new Point3D(r,b,z),blt=new Point3D(l,t,k),brt=new Point3D(r,t,k),blb=new Point3D(l,b,k),brb=new Point3D(r,b,k);
            Face(g,src,u+td,v+td,tw,th,flt,frt,frb,flb,mirror,inflate>0);
            Face(g,src,u+td+tw+td,v+td,tw,th,brt,blt,blb,brb,mirror,inflate>0);
            Face(g,src,mirror?u+td+tw:u,v+td,td,th,blt,flt,flb,blb,mirror,inflate>0);
            Face(g,src,mirror?u:u+td+tw,v+td,td,th,frt,brt,brb,frb,mirror,inflate>0);
            Face(g,src,u+td,v,tw,td,blt,brt,frt,flt,mirror,inflate>0);
            Face(g,src,u+td+tw,v,tw,td,flb,frb,brb,blb,mirror,inflate>0);
        }
        static void Face(Model3DGroup g,BitmapSource src,int x,int y,int w,int h,Point3D a,Point3D b,Point3D c,Point3D d,bool mirror,bool overlay) {
            var crop=new CroppedBitmap(src,new Int32Rect(x,y,w,h));var bgra=new FormatConvertedBitmap(crop,PixelFormats.Bgra32,null,0);
            byte[] raw=new byte[w*h*4];bgra.CopyPixels(raw,w*4,0);
            bool visible=false;for(int i=3;i<raw.Length;i+=4){if(raw[i]>0)visible=true;if(!overlay)raw[i]=255;}
            if(overlay&&!visible)return;
            // Expand by a whole number using nearest-neighbour sampling, avoiding blurry texels.
            const int scale=12;int width=w*scale,height=h*scale;byte[] pixels=new byte[width*height*4];
            for(int j=0;j<height;j++)for(int i=0;i<width;i++){int p=((j/scale)*w+(mirror?w-1-i/scale:i/scale))*4;Buffer.BlockCopy(raw,p,pixels,(j*width+i)*4,4);}
            var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
            var brush=new ImageBrush(image){Stretch=Stretch.Fill};RenderOptions.SetBitmapScalingMode(brush,BitmapScalingMode.NearestNeighbor);
            var mat=new DiffuseMaterial(brush);
            var mesh=new MeshGeometry3D{Positions=new Point3DCollection{a,b,c,d},TextureCoordinates=new PointCollection{new Point(0,0),new Point(1,0),new Point(1,1),new Point(0,1)},TriangleIndices=new Int32Collection{0,2,1,0,3,2}};
            // Winding points outwards. BackMaterial is omitted to improve overlay depth.
            g.Children.Add(new GeometryModel3D(mesh,mat));
        }
        internal static void RunTests() {
            var bitmap=DefaultSkin();var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=new MemoryStream()){encoder.Save(stream);var decoded=Decode(stream.ToArray());if(decoded.PixelWidth!=64||decoded.PixelHeight!=64)throw new Exception("Skin PNG invalide.");var view=new SkinView(new Viewport3D());view.Show(decoded,false);view.Show(decoded,true);view.Rotate(90);}
            var legacy=new CroppedBitmap(bitmap,new Int32Rect(0,0,64,32));var test=new SkinView(new Viewport3D());test.Show(legacy,false);
            bool rejected=false;try{Decode(new byte[24]);}catch(IOException){rejected=true;}if(!rejected)throw new Exception("Validation PNG échouée.");
        }
    }
}


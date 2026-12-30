using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Aragonite {
    // A native, real-time opening cinematic; no MP4, external player, audio,
    // or artificial loading delay. It follows the real preparation progress.
    internal sealed class LaunchCinematic {
        readonly Grid overlay, backdrop, reveal, progressPane, orbitLayer;
        readonly Image scene;
        readonly ScaleTransform sceneScale;
        readonly TranslateTransform sceneShift, revealShift, beamShift, titleShift;
        readonly ScaleTransform logoScale;
        readonly RotateTransform haloRotation, orbitRingRotation, orbitDotRotationA, orbitDotRotationB;
        readonly Rectangle beam;
        readonly TextBlock title;
        readonly Border logoHalo, progressTrack, progressFill, sweep;
        readonly TextBlock overline, phase, detail, progressValue, gameTag;
        readonly Button returnButton;
        readonly CrystalParticles particles;
        readonly DispatcherTimer timer;
        readonly Stopwatch clock = new Stopwatch();
        static readonly string[] LoadingHints = new[] {
            "Minecraft démarre — préparation des ressources et des mods…",
            "Chargement des modules NeoForge et des ressources du jeu…",
            "La fenêtre de Minecraft va bientôt s’ouvrir…"
        };
        bool preview, determinate, finished, shown, loading;
        double progress, loadingStartedAt;
        int loadingHint = -1;

        static SolidColorBrush Color(string value) { var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); b.Freeze(); return b; }
        static LinearGradientBrush Gradient(string first,string last,Point start,Point end) {
            return new LinearGradientBrush((Color)ColorConverter.ConvertFromString(first),(Color)ColorConverter.ConvertFromString(last),start,end);
        }
        static TextBlock Text(string text,double size,string color="White",FontWeight? weight=null) {
            return new TextBlock { Text=text,FontSize=size,Foreground=Color(color),FontWeight=weight??FontWeights.Normal,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("Segoe UI") };
        }
        static System.Windows.Shapes.Path Shape(string data,string color) {
            return new System.Windows.Shapes.Path { Data=Geometry.Parse(data),Fill=Color(color),Stretch=Stretch.None };
        }
        internal LaunchCinematic(Grid parent,ImageSource artwork) {
            overlay=new Grid { Background=Color("#090B14"),ClipToBounds=true,Visibility=Visibility.Collapsed };
            Grid.SetRow(overlay,1); Panel.SetZIndex(overlay,100);
            parent.Children.Add(overlay);

            backdrop=new Grid { ClipToBounds=true,IsHitTestVisible=false };
            overlay.Children.Add(backdrop);
            sceneScale=new ScaleTransform(1.055,1.055); sceneShift=new TranslateTransform();
            var camera=new TransformGroup(); camera.Children.Add(sceneScale); camera.Children.Add(sceneShift);
            scene=new Image { Source=artwork,Stretch=Stretch.UniformToFill,RenderTransformOrigin=new Point(.55,.48),RenderTransform=camera };
            backdrop.Children.Add(scene);
            var shade=new Rectangle { Fill=new LinearGradientBrush(new GradientStopCollection {
                new GradientStop((Color)ColorConverter.ConvertFromString("#EF080A15"),0),
                new GradientStop((Color)ColorConverter.ConvertFromString("#DC101020"),.24),
                new GradientStop((Color)ColorConverter.ConvertFromString("#94100D23"),.49),
                new GradientStop((Color)ColorConverter.ConvertFromString("#10110E22"),.78),
                new GradientStop((Color)ColorConverter.ConvertFromString("#29101020"),1)
            },new Point(0,.5),new Point(1,.5)) };
            backdrop.Children.Add(shade);
            backdrop.Children.Add(new Rectangle { Fill=Gradient("#B20A0A14","#E80C0D17",new Point(.5,0),new Point(.5,1)),Opacity=.32 });
            var vignette=new RadialGradientBrush { Center=new Point(.61,.43),GradientOrigin=new Point(.61,.43),RadiusX=.82,RadiusY=.8 };
            vignette.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#00080A13"),.36));
            vignette.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#D9080A13"),1));
            backdrop.Children.Add(new Rectangle { Fill=vignette });
            beamShift=new TranslateTransform(-400,0);
            var beamTransform=new TransformGroup();beamTransform.Children.Add(new RotateTransform(-19));beamTransform.Children.Add(beamShift);
            beam=new Rectangle { Width=230,HorizontalAlignment=HorizontalAlignment.Left,Opacity=.28,RenderTransformOrigin=new Point(.5,.5),RenderTransform=beamTransform,
                Fill=new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop((Color)ColorConverter.ConvertFromString("#008B69FF"),0),
                    new GradientStop((Color)ColorConverter.ConvertFromString("#6DD9C5FF"),.58),
                    new GradientStop((Color)ColorConverter.ConvertFromString("#008B69FF"),1)
                },new Point(0,.5),new Point(1,.5)) };
            backdrop.Children.Add(beam);
            particles=new CrystalParticles { IsHitTestVisible=false };
            overlay.Children.Add(particles);

            var content=new Grid { Margin=new Thickness(46,27,46,29) };
            content.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height=new GridLength(1,GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            overlay.Children.Add(content);

            var header=new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            Grid.SetRow(header,0); content.Children.Add(header);
            var status=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            status.Children.Add(new Border{Width=8,Height=8,CornerRadius=new CornerRadius(4),Background=Color("#B4A0FF"),Margin=new Thickness(0,0,9,0)});
            overline=Text("ARAGONITE  /  LANCEMENT",12,"#D4C9FF",FontWeights.SemiBold);
            status.Children.Add(overline); header.Children.Add(status);
            returnButton=new Button { Content="Retour au launcher",Padding=new Thickness(16,11,16,11),VerticalAlignment=VerticalAlignment.Top,Background=Color("#C51A2032"),BorderBrush=Color("#62617C"),Foreground=Color("#F2F1F8"),FontSize=13 };
            returnButton.Click+=delegate { Dismiss(); };
            Grid.SetColumn(returnButton,1);header.Children.Add(returnButton);

            reveal=new Grid { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(28,0,0,32),MaxWidth=695 };
            revealShift=new TranslateTransform(); reveal.RenderTransform=revealShift;
            Grid.SetRow(reveal,1);content.Children.Add(reveal);
            var hero=new StackPanel { HorizontalAlignment=HorizontalAlignment.Left };
            reveal.Children.Add(hero);
            var logoBox=new Grid { Width=152,Height=152,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(-22,-22,0,1) };
            logoHalo=new Border{Width=105,Height=105,CornerRadius=new CornerRadius(53),Background=Color("#1F9B6AFF"),BorderBrush=Color("#69A58BEE"),BorderThickness=new Thickness(1),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            logoBox.Children.Add(logoHalo);
            haloRotation=new RotateTransform();
            logoBox.Children.Add(new Ellipse{Width=106,Height=106,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Stroke=Color("#8DC7B1FF"),StrokeThickness=1,StrokeDashArray=new DoubleCollection{9,36,3,36},RenderTransformOrigin=new Point(.5,.5),RenderTransform=haloRotation});
            orbitRingRotation=new RotateTransform(); orbitDotRotationA=new RotateTransform(); orbitDotRotationB=new RotateTransform(180);
            orbitLayer=new Grid { Width=152, Height=152, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center, Visibility=Visibility.Collapsed, IsHitTestVisible=false };
            orbitLayer.Children.Add(new Ellipse{Width=146,Height=146,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Stroke=Color("#36C5B5FF"),StrokeThickness=1,StrokeDashArray=new DoubleCollection{2,7},RenderTransformOrigin=new Point(.5,.5),RenderTransform=orbitRingRotation,Effect=new DropShadowEffect{Color=(Color)ColorConverter.ConvertFromString("#7755E8"),BlurRadius=14,ShadowDepth=0,Opacity=.55}});
            var orbitTrackA=new Grid{Width=152,Height=152,RenderTransformOrigin=new Point(.5,.5),RenderTransform=orbitDotRotationA};
            orbitTrackA.Children.Add(new Ellipse{Width=7,Height=7,Fill=Color("#6FD8FF"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Effect=new DropShadowEffect{Color=(Color)ColorConverter.ConvertFromString("#6FD8FF"),BlurRadius=12,ShadowDepth=0,Opacity=.95}});
            var orbitTrackB=new Grid{Width=152,Height=152,RenderTransformOrigin=new Point(.5,.5),RenderTransform=orbitDotRotationB};
            orbitTrackB.Children.Add(new Ellipse{Width=5,Height=5,Fill=Color("#D7C6FF"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Effect=new DropShadowEffect{Color=(Color)ColorConverter.ConvertFromString("#BBA8FF"),BlurRadius=10,ShadowDepth=0,Opacity=.95}});
            orbitLayer.Children.Add(orbitTrackA); orbitLayer.Children.Add(orbitTrackB);
            logoBox.Children.Add(orbitLayer);
            var crystal=new Canvas { Width=71,Height=80,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
            logoScale=new ScaleTransform(1,1);crystal.RenderTransformOrigin=new Point(.5,.5);crystal.RenderTransform=logoScale;
            crystal.Children.Add(Shape("M35.5,0 L69,20 69,60 35.5,80 2,60 2,20 Z","#6D4BE1"));
            crystal.Children.Add(Shape("M35.5,0 L69,20 35.5,44 2,20 Z","#CBB4FF"));
            crystal.Children.Add(Shape("M35.5,0 L35.5,44 2,20 Z","#A883F9"));
            crystal.Children.Add(Shape("M35.5,44 L69,20 69,60 35.5,80 Z","#4930A6"));
            crystal.Children.Add(Shape("M35.5,12 L58,66 45,66 35.5,42 26,66 13,66 Z","#1D1739"));
            logoBox.Children.Add(crystal); hero.Children.Add(logoBox);
            var eyebrow=Text("L’AVENTURE COMMENCE",14,"#D3C4FF",FontWeights.SemiBold); eyebrow.Margin=new Thickness(0,0,0,11); hero.Children.Add(eyebrow);
            title=Text("ARAGONITE",68,"#F5F1FF",FontWeights.Bold);title.Margin=new Thickness(-3,0,0,0);titleShift=new TranslateTransform();title.RenderTransform=titleShift;hero.Children.Add(title);
            var rule=new Border{Width=98,Height=3,CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Left,Background=Gradient("#A98DFF","#5850DE",new Point(0,0),new Point(1,0)),Margin=new Thickness(1,16,0,17)};
            hero.Children.Add(rule);
            gameTag=Text("Minecraft Java Edition  ·  NeoForge",17,"#DAD5EF",FontWeights.SemiBold);hero.Children.Add(gameTag);

            var pane=new Border { Background=Color("#EC111523"),CornerRadius=new CornerRadius(16),BorderBrush=Color("#5D526F"),BorderThickness=new Thickness(1),Padding=new Thickness(23,18,23,19) };
            Grid.SetRow(pane,2);content.Children.Add(pane);
            progressPane=new Grid();pane.Child=progressPane;
            progressPane.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            progressPane.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            progressPane.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var top=new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            phase=Text("Préparation du jeu",21,"#F7F5FF",FontWeights.SemiBold);
            top.Children.Add(phase);progressValue=Text("—",20,"#C5B2FF",FontWeights.SemiBold); progressValue.Margin=new Thickness(16,0,0,0);
            Grid.SetColumn(progressValue,1);top.Children.Add(progressValue);progressPane.Children.Add(top);
            progressTrack=new Border{Height=7,CornerRadius=new CornerRadius(4),Background=Color("#39384F"),ClipToBounds=true,Margin=new Thickness(0,13,0,11)};
            var trackGrid=new Grid{ClipToBounds=true};progressTrack.Child=trackGrid;
            progressFill=new Border{HorizontalAlignment=HorizontalAlignment.Left,Width=0,CornerRadius=new CornerRadius(4),Background=Gradient("#7555F0","#D1B3FF",new Point(0,0),new Point(1,0))};
            sweep=new Border{Width=150,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(4),Background=Gradient("#009C84F8","#A6D9C6FF",new Point(0,.5),new Point(1,.5)),RenderTransform=new TranslateTransform(-150,0)};
            trackGrid.Children.Add(progressFill);trackGrid.Children.Add(sweep);
            Grid.SetRow(progressTrack,1);progressPane.Children.Add(progressTrack);
            detail=Text("Initialisation de la session Aragonite…",14,"#BFC0D6");detail.MaxHeight=76;Grid.SetRow(detail,2);progressPane.Children.Add(detail);
            timer=new DispatcherTimer(DispatcherPriority.Render) { Interval=TimeSpan.FromMilliseconds(33) };
            timer.Tick+=delegate { Draw(clock.Elapsed.TotalSeconds); };
            parent.Unloaded+=delegate { timer.Stop(); };
        }
        internal bool Visible { get { return shown; } }
        internal bool IsLoading { get { return loading; } }
        internal void Show(bool isPreview,string version,string loader,bool renderOnly=false) {
            preview=isPreview; finished=false; determinate=false;progress=0;loading=false;loadingHint=-1;
            orbitLayer.Visibility=Visibility.Collapsed;
            overline.Text=isPreview?"ARAGONITE  /  APERÇU":"ARAGONITE  /  LANCEMENT";
            returnButton.Content=isPreview?"Fermer l’aperçu":"Retour au launcher";
            gameTag.Text="Minecraft "+version+"  ·  NeoForge "+loader;
            phase.Text=isPreview?"Aperçu de la cinématique":"Préparation du jeu";
            detail.Text=isPreview?"Animation intégrée au launcher. Aucun téléchargement n’est lancé.":"Initialisation de la session Aragonite…";
            progressValue.Text=isPreview?"":"—";
            progressTrack.Visibility=isPreview?Visibility.Collapsed:Visibility.Visible;
            phase.Foreground=Color("#F7F5FF");
            shown=true; overlay.Visibility=Visibility.Visible; overlay.UpdateLayout();
            clock.Restart();
            if(renderOnly){Draw(3.2);timer.Stop();}else { Draw(0);timer.Start(); }
        }
        internal void BeginLoading() {
            if(!Visible||preview||finished)return;
            loading=true;determinate=false;progress=0;loadingHint=-1;
            loadingStartedAt=clock.Elapsed.TotalSeconds;
            phase.Text="Chargement de Minecraft"; phase.Foreground=Color("#F7F5FF");
            detail.Text=LoadingHints[0];
            progressTrack.Visibility=Visibility.Visible;
            orbitLayer.Visibility=Visibility.Visible;
            returnButton.Content="Retour au launcher";
            Draw(loadingStartedAt);
        }
        internal void Update(string stage,double? percent) {
            if(!Visible||preview||finished||loading)return;
            phase.Text=stage;
            determinate=percent.HasValue;
            progress=percent.HasValue?Math.Max(0,Math.Min(100,percent.Value)):0;
            progressValue.Text=determinate?Math.Round(progress)+" %":"—";
            Draw(clock.Elapsed.TotalSeconds);
        }
        internal void Detail(string text) { if(Visible&&!preview&&!finished&&!loading) detail.Text=text; }
        internal void Complete(string stage,string message,bool error) {
            if(!Visible||preview)return;
            finished=true;loading=false;orbitLayer.Visibility=Visibility.Collapsed;determinate=true;progress=error?0:100;
            phase.Text=stage;phase.Foreground=Color(error?"#FFB6C5":"#E3D9FF");detail.Text=message;
            progressValue.Text=error?"":"100 %";
            returnButton.Content="Revenir à l’accueil";
            Draw(clock.Elapsed.TotalSeconds);
        }
        internal void Hide() {
            shown=false;loading=false;timer.Stop();clock.Stop();orbitLayer.Visibility=Visibility.Collapsed;overlay.Visibility=Visibility.Collapsed;
        }
        internal void Dismiss() { Hide(); }
        internal void Draw(double time) {
            // Respect Windows' reduced-motion animation preference.
            bool animate=SystemParameters.ClientAreaAnimation;
            double t=animate?time:3.2;
            double slow=(Math.Sin(t*.23)+1)/2;
            sceneScale.ScaleX=sceneScale.ScaleY=1.055+.065*slow;
            sceneShift.X=animate?-13*slow:0;sceneShift.Y=animate?7*Math.Sin(t*.28):0;
            beamShift.X=animate?((t*.14)%1)*(overlay.ActualWidth+600)-330:-350;
            double revealAmount=Math.Max(0,Math.Min(1,(t-.12)/.85));
            double eased=1-Math.Pow(1-revealAmount,3);
            reveal.Opacity=eased; revealShift.Y=25*(1-eased);
            double titleReveal=Math.Max(0,Math.Min(1,(t-.36)/.72)); double titleEase=1-Math.Pow(1-titleReveal,3);
            title.Opacity=titleEase;titleShift.X=-15*(1-titleEase);
            double loadingTime=loading?(animate?Math.Max(0,t-loadingStartedAt):.9):0;
            logoHalo.Opacity=.65+.22*Math.Sin(t*(loading?1.9:1.6)); logoScale.ScaleX=logoScale.ScaleY=1+(loading?.045:.025)*Math.Sin(t*(loading?2.6:1.8));
            haloRotation.Angle=loading?t*38:t*9;
            if(loading) {
                orbitDotRotationA.Angle=loadingTime*150;
                orbitDotRotationB.Angle=180-loadingTime*105;
                orbitRingRotation.Angle=-loadingTime*24;
                int dots=1+(int)((loadingTime*2.4)%3);
                progressValue.Text=dots==1?"•":dots==2?"•  •":"•  •  •";
                int hint=(int)(loadingTime/3.2)%LoadingHints.Length;
                if(hint!=loadingHint){loadingHint=hint;detail.Text=LoadingHints[hint];}
            }
            particles.Time=t;particles.InvalidateVisual();
            double width=Math.Max(0,progressTrack.ActualWidth);
            progressFill.Width=determinate?width*progress/100:0;
            sweep.Visibility=determinate||preview||finished?Visibility.Collapsed:Visibility.Visible;
            sweep.Width=Math.Min(loading?230:190,Math.Max(32,width*(loading?.3:.24)));
            if(!determinate) ((TranslateTransform)sweep.RenderTransform).X=animate?((t*(loading?.85:.52))%1)*(width+sweep.Width)-sweep.Width:0;
        }
        sealed class CrystalParticles : FrameworkElement {
            struct Particle { public double X,Y,Speed,Size,Phase; public bool Diamond; }
            readonly List<Particle> cloud=new List<Particle>();
            readonly Brush light=Color("#C5B5FF"),blue=Color("#BCEEFF"),violet=Color("#9B72FF");
            internal double Time;
            public CrystalParticles() {
                var random=new Random(4242);
                for(int i=0;i<56;i++) cloud.Add(new Particle{X=random.NextDouble(),Y=random.NextDouble(),Speed=.007+random.NextDouble()*.016,Size=1+random.NextDouble()*3.8,Phase=random.NextDouble()*Math.PI*2,Diamond=i%7==0});
            }
            protected override void OnRender(DrawingContext dc) {
                base.OnRender(dc);
                if(ActualWidth<=0||ActualHeight<=0)return;
                foreach(var p in cloud) {
                    double y=(p.Y-Time*p.Speed)%1;if(y<0)y+=1;
                    double x=p.X*ActualWidth+Math.Sin(Time*.44+p.Phase)*21;
                    var center=new Point(x,y*ActualHeight);
                    double alpha=(.19+.44*(.5+.5*Math.Sin(Time*1.2+p.Phase)))*(p.X<.42?.48:1);
                    dc.PushOpacity(alpha);
                    Brush color=p.Diamond?blue:p.X>.58?light:violet;
                    if(p.Diamond) {
                        var geo=new StreamGeometry(); using(var context=geo.Open()){ context.BeginFigure(new Point(center.X,center.Y-p.Size*1.6),true,true);context.LineTo(new Point(center.X+p.Size*.7,center.Y),true,false);context.LineTo(new Point(center.X,center.Y+p.Size*1.6),true,false);context.LineTo(new Point(center.X-p.Size*.7,center.Y),true,false);}
                        geo.Freeze();dc.DrawGeometry(color,null,geo);
                    } else {dc.DrawEllipse(color,null,center,p.Size*.55,p.Size*.55);}
                    dc.Pop();
                }
            }
        }
    }
}


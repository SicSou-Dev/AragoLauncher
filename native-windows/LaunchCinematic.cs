using System;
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
        readonly Border progressCard;
        readonly Image scene;
        readonly ScaleTransform sceneScale;
        readonly TranslateTransform sceneShift, revealShift, beamShift, titleShift, progressCardShift;
        readonly ScaleTransform logoScale;
        readonly RotateTransform haloRotation, orbitRingRotation, orbitDotRotationA, orbitDotRotationB;
        readonly Rectangle beam;
        readonly TextBlock title;
        readonly Border logoHalo, progressTrack, progressFill, sweep;
        readonly TextBlock overline, phase, detail, progressValue, gameTag;
        readonly Button returnButton;
        readonly DispatcherTimer timer;
        readonly Stopwatch clock = new Stopwatch();
        static readonly string[] LoadingHints = new[] {
            "Vérification des fichiers du jeu…",
            "Préparation de Minecraft et des mods…",
            "Minecraft va démarrer."
        };
        bool preview, renderOnly, determinate, finished, shown, loading;
        double progress, displayedProgress, loadingStartedAt, lastDrawTime;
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
            overlay=new Grid { Background=Color("#1E1E1E"),ClipToBounds=true,Visibility=Visibility.Collapsed };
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
            backdrop.Visibility=Visibility.Collapsed;
            var content=new Grid { Margin=new Thickness(24) };
            content.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height=new GridLength(1,GridUnitType.Star) });
            overlay.Children.Add(content);

            var header=new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            Grid.SetRow(header,0); content.Children.Add(header);
            var status=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            status.Children.Add(new Border{Width=8,Height=8,CornerRadius=new CornerRadius(4),Background=Color("#8AB4F8"),Margin=new Thickness(0,0,9,0)});
            overline=Text("Aragonite Launcher",12,"#C5C5C5",FontWeights.Normal);
            status.Children.Add(overline); header.Children.Add(status);
            returnButton=new Button { Content="Retour au launcher",Padding=new Thickness(12,7,12,7),VerticalAlignment=VerticalAlignment.Top,Background=Color("#2D2D30"),BorderBrush=Color("#555555"),Foreground=Color("#E8EAED"),FontSize=13 };
            returnButton.Click+=delegate { Dismiss(); };
            Grid.SetColumn(returnButton,1);header.Children.Add(returnButton);

            var launchBody=new StackPanel { MaxWidth=760,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
            Grid.SetRow(launchBody,1);content.Children.Add(launchBody);
            reveal=new Grid { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(10,0,10,14),MaxWidth=695 };
            revealShift=new TranslateTransform(); reveal.RenderTransform=revealShift;
            launchBody.Children.Add(reveal);
            var hero=new StackPanel { HorizontalAlignment=HorizontalAlignment.Left };
            reveal.Children.Add(hero);
            var logoBox=new Grid { Width=152,Height=152,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(-22,-22,0,1),Visibility=Visibility.Collapsed };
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
            var eyebrow=Text("État du jeu",14,"#A0A0A0",FontWeights.Normal); eyebrow.Margin=new Thickness(0,0,0,6); hero.Children.Add(eyebrow);
            title=Text("Minecraft",32,"#F3F3F3",FontWeights.SemiBold);title.Margin=new Thickness(0,0,0,0);titleShift=new TranslateTransform();title.RenderTransform=titleShift;hero.Children.Add(title);
            var rule=new Border{Width=98,Height=1,CornerRadius=new CornerRadius(0),HorizontalAlignment=HorizontalAlignment.Left,Background=Color("#555555"),Margin=new Thickness(0,12,0,12)};
            hero.Children.Add(rule);
            gameTag=Text("Minecraft Java Edition  ·  NeoForge",14,"#C5C5C5",FontWeights.Normal);hero.Children.Add(gameTag);

            progressCard=new Border { Width=680,Background=Color("#252526"),CornerRadius=new CornerRadius(8),BorderBrush=Color("#3C3C3C"),BorderThickness=new Thickness(1),Padding=new Thickness(18) };
            progressCardShift=new TranslateTransform();
            progressCard.RenderTransform=progressCardShift;
            launchBody.Children.Add(progressCard);
            progressPane=new Grid();progressCard.Child=progressPane;
            progressPane.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            progressPane.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            progressPane.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var top=new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            phase=Text("Préparation du jeu",16,"#F3F3F3",FontWeights.SemiBold);
            top.Children.Add(phase);progressValue=Text("—",14,"#E8EAED",FontWeights.Normal); progressValue.Margin=new Thickness(16,0,0,0);
            Grid.SetColumn(progressValue,1);top.Children.Add(progressValue);progressPane.Children.Add(top);
            progressTrack=new Border{Height=5,CornerRadius=new CornerRadius(3),Background=Color("#444444"),ClipToBounds=true,Margin=new Thickness(0,12,0,10)};
            var trackGrid=new Grid{ClipToBounds=true};progressTrack.Child=trackGrid;
            progressFill=new Border{HorizontalAlignment=HorizontalAlignment.Left,Width=0,CornerRadius=new CornerRadius(3),Background=Color("#5F82C1")};
            sweep=new Border{Width=150,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(3),Background=Color("#8AB4F8"),RenderTransform=new TranslateTransform(-150,0)};
            trackGrid.Children.Add(progressFill);trackGrid.Children.Add(sweep);
            Grid.SetRow(progressTrack,1);progressPane.Children.Add(progressTrack);
            detail=Text("Préparation de Minecraft…",13,"#C5C5C5");detail.MaxHeight=76;Grid.SetRow(detail,2);progressPane.Children.Add(detail);
            timer=new DispatcherTimer(DispatcherPriority.Render) { Interval=TimeSpan.FromMilliseconds(33) };
            timer.Tick+=delegate { Draw(clock.Elapsed.TotalSeconds); };
            parent.Unloaded+=delegate { timer.Stop(); };
        }
        internal bool Visible { get { return shown; } }
        internal bool IsLoading { get { return loading; } }
        internal void Show(bool isPreview,string version,string loader,bool renderOnly=false) {
            preview=isPreview; this.renderOnly=renderOnly; finished=false; determinate=false;progress=displayedProgress=0;loading=false;loadingHint=-1;lastDrawTime=0;
            orbitLayer.Visibility=Visibility.Collapsed;
            overline.Text=isPreview?"Aperçu":"Aragonite Launcher";
            returnButton.Content=isPreview?"Fermer l’aperçu":"Retour au launcher";
            gameTag.Text="Minecraft "+version+"  ·  NeoForge "+loader;
            phase.Text=isPreview?"Aperçu":"Préparation du jeu";
            detail.Text=isPreview?"Aperçu de l’interface de lancement.":"Préparation de Minecraft…";
            progressValue.Text=isPreview?"":"—";
            progressTrack.Visibility=isPreview?Visibility.Collapsed:Visibility.Visible;
            phase.Foreground=Color("#F3F3F3");
            shown=true; overlay.Visibility=Visibility.Visible; overlay.UpdateLayout();
            clock.Restart();
            if(renderOnly){Draw(3.2);timer.Stop();}else { Draw(0);timer.Start(); }
        }
        internal void BeginLoading() {
            if(!Visible||preview||finished)return;
            loading=true;determinate=false;progress=0;loadingHint=-1;
            loadingStartedAt=clock.Elapsed.TotalSeconds;
            phase.Text="Chargement de Minecraft"; phase.Foreground=Color("#F3F3F3");
            detail.Text=LoadingHints[0];
            progressTrack.Visibility=Visibility.Visible;
            orbitLayer.Visibility=Visibility.Collapsed;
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
            phase.Text=stage;phase.Foreground=Color(error?"#F28B82":"#81C995");detail.Text=message;
            progressValue.Text=error?"":"100 %";
            returnButton.Content="Revenir à l’accueil";
            Draw(clock.Elapsed.TotalSeconds);
        }
        internal void Hide() {
            shown=false;loading=false;timer.Stop();clock.Stop();orbitLayer.Visibility=Visibility.Collapsed;overlay.Visibility=Visibility.Collapsed;
        }
        internal void Dismiss() { Hide(); }
        internal void Draw(double time) {
            bool animate=SystemParameters.ClientAreaAnimation;
            double t=animate?time:3.2;
            double elapsed=Math.Max(0,t-lastDrawTime);
            lastDrawTime=t;
            double entrance=Math.Max(0,Math.Min(1,t/.42));
            double eased=1-Math.Pow(1-entrance,3);
            sceneScale.ScaleX=sceneScale.ScaleY=1.055;
            sceneShift.X=sceneShift.Y=beamShift.X=0;
            reveal.Opacity=eased;title.Opacity=1;
            revealShift.Y=(1-eased)*12;titleShift.X=0;
            progressCard.Opacity=eased;
            progressCardShift.Y=(1-eased)*8;
            double loadingTime=loading?(animate?Math.Max(0,t-loadingStartedAt):.9):0;
            logoHalo.Opacity=0; logoScale.ScaleX=logoScale.ScaleY=1; haloRotation.Angle=0;
            if(loading) {
                orbitDotRotationA.Angle=loadingTime*150;
                orbitDotRotationB.Angle=180-loadingTime*105;
                orbitRingRotation.Angle=-loadingTime*24;
                int dots=1+(int)((loadingTime*2.4)%3);
                progressValue.Text=dots==1?"•":dots==2?"•  •":"•  •  •";
                int hint=(int)(loadingTime/3.2)%LoadingHints.Length;
                if(hint!=loadingHint){loadingHint=hint;detail.Text=LoadingHints[hint];}
            }
            double width=Math.Max(0,progressTrack.ActualWidth);
            if(!determinate) displayedProgress=0;
            else if(renderOnly||!animate) displayedProgress=progress;
            else {
                double blend=1-Math.Exp(-Math.Min(elapsed,.25)*12);
                displayedProgress+=(progress-displayedProgress)*blend;
                if(Math.Abs(progress-displayedProgress)<.08)displayedProgress=progress;
            }
            progressFill.Width=determinate?width*displayedProgress/100:0;
            sweep.Visibility=determinate||preview||finished?Visibility.Collapsed:Visibility.Visible;
            sweep.Width=Math.Min(loading?230:190,Math.Max(32,width*(loading?.3:.24)));
            if(!determinate) ((TranslateTransform)sweep.RenderTransform).X=animate?((t*(loading?.85:.52))%1)*(width+sweep.Width)-sweep.Width:0;
        }
    }
}


using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WifiHeatMap1
{
    public partial class DashboardWindow
    {
        private IndoorAreaMask? _reviewedMask;
        private int _reviewedMaskRevision = -1;

        private async void BtnAiPreview_Click(object sender, RoutedEventArgs e)
        {
            if (_floorPlan == null || _isOptimizing) return;
            BtnAiPreview.IsEnabled=false;
            try
            {
                var image=_floorPlan;
                int revision=_planningRevision;
                var walls=_walls.Select(w=>new WallSegment
                {
                    Start=w.Start, End=w.End, Material=w.Material,
                    CustomAttenuationDb=w.CustomAttenuationDb
                }).ToList();
                double width=PlanningCanvas.Width, height=PlanningCanvas.Height;
                var detected=await Task.Run(()=>IndoorAreaMask.Detect(image,width,height,walls));
                if(revision!=_planningRevision) return;

                var edited=_reviewedMaskRevision==revision && _reviewedMask!=null ? _reviewedMask : detected;
                var history=new Stack<IndoorAreaMask>();
                var corners=new List<Point>();
                bool include=true;
                bool drawing=false;

                var grid=new Grid {Width=width,Height=height,ClipToBounds=true,Background=Brushes.White};
                grid.Children.Add(new Image {Source=image,Stretch=Stretch.Fill,IsHitTestVisible=false});
                var maskImage=new Image {Source=edited.Preview(),Stretch=Stretch.Fill,IsHitTestVisible=false};
                grid.Children.Add(maskImage);
                var overlay=new Canvas {IsHitTestVisible=false};
                grid.Children.Add(overlay);
                var view=new Viewbox {Stretch=Stretch.Uniform,Child=grid};
                var panel=new DockPanel {Margin=new Thickness(10)};
                var toolbar=new WrapPanel {Margin=new Thickness(0,0,0,8)};
                DockPanel.SetDock(toolbar,Dock.Top);
                panel.Children.Add(toolbar);
                var legend=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
                DockPanel.SetDock(legend,Dock.Top);
                panel.Children.Add(legend);
                panel.Children.Add(view);
                var window=new Window {Owner=this,Title="Property coverage — review and correct",
                    Width=1100,Height=800,MinWidth=650,MinHeight=450,Content=panel};

                void Refresh(string message="")
                {
                    maskImage.Source=edited.Preview();
                    legend.Text=edited.DetectionMode+"\nGreen = Wi-Fi coverage area (rooms, patios and terraces); red = excluded. "+
                        (string.IsNullOrEmpty(message) ?
                        "Review the plan. If needed, draw an include or exclude polygon, apply it, then select Use this mask." : message);
                }
                void DrawCorners()
                {
                    overlay.Children.Clear();
                    if(corners.Count==0) return;
                    var line=new Polyline {Stroke=include?Brushes.LimeGreen:Brushes.OrangeRed,
                        StrokeThickness=3,Points=new PointCollection(corners)};
                    overlay.Children.Add(line);
                    foreach(Point p in corners)
                    {
                        var dot=new Ellipse {Width=8,Height=8,Fill=Brushes.White,Stroke=Brushes.Black,StrokeThickness=1};
                        Canvas.SetLeft(dot,p.X-4);Canvas.SetTop(dot,p.Y-4);
                        overlay.Children.Add(dot);
                    }
                }
                void AddButton(string title, Action action)
                {
                    var button=new Button {Content=title,Padding=new Thickness(9,5,9,5),
                        Margin=new Thickness(0,0,6,5)};
                    button.Click+=(_,_)=>action();
                    toolbar.Children.Add(button);
                }
                void Start(bool add)
                {
                    corners.Clear(); include=add; drawing=true; DrawCorners();
                    Refresh("Click the corners of the "+(add?"included":"excluded")+" area in order, then Apply polygon.");
                }
                grid.MouseLeftButtonDown+=(_,args)=>
                {
                    if(!drawing || corners.Count>=100) return;
                    var p=args.GetPosition(grid);
                    corners.Add(new Point(Math.Clamp(p.X,0,width),Math.Clamp(p.Y,0,height)));
                    DrawCorners();
                };
                AddButton("Include coverage polygon",()=>Start(true));
                AddButton("Exclude outside-property polygon",()=>Start(false));
                AddButton("Apply polygon",()=>
                {
                    if(corners.Count<3){Refresh("Choose at least three corners.");return;}
                    history.Push(edited); edited=edited.WithPolygon(corners,include);
                    corners.Clear();drawing=false;DrawCorners();Refresh("Correction applied to preview.");
                });
                AddButton("Undo",()=>
                {
                    if(corners.Count>0){corners.RemoveAt(corners.Count-1);DrawCorners();return;}
                    if(history.Count>0){edited=history.Pop();Refresh();}
                });
                AddButton("Reset to AI",()=>
                {
                    corners.Clear();drawing=false;history.Clear();edited=detected;
                    DrawCorners();Refresh();
                });
                AddButton("Use this mask",()=>
                {
                    if(corners.Count>0){Refresh("Apply or reset the unfinished polygon first.");return;}
                    _reviewedMask=edited;_reviewedMaskRevision=revision;
                    ClearSuggestion();
                    TxtOptimizerResult.Text="Reviewed property coverage mask selected. Run optimization.";
                    window.DialogResult=true;
                });
                Refresh();
                window.ShowDialog();
            }
            catch(Exception ex)
            {
                MessageBox.Show(ex.Message,"AI detection",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally {BtnAiPreview.IsEnabled=true;}
        }
    }
}

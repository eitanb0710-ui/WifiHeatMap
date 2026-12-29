using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WifiHeatMap1
{
    public partial class DashboardWindow
    {
        private async void BtnAiPreview_Click(object sender, RoutedEventArgs e)
        {
            if (_floorPlan == null) return;
            BtnAiPreview.IsEnabled=false;
            try
            {
                var image=_floorPlan;
                var walls=_walls.Select(w=>new WallSegment
                {
                    Start=w.Start, End=w.End, Material=w.Material,
                    CustomAttenuationDb=w.CustomAttenuationDb
                }).ToList();
                double width=image.Width,height=image.Height;
                var detected=await Task.Run(()=>IndoorAreaMask.Detect(image,width,height,walls));
                var preview=detected.Preview();
                var grid=new Grid();
                grid.Children.Add(new Image {Source=image,Stretch=Stretch.Uniform});
                grid.Children.Add(new Image {Source=preview,Stretch=Stretch.Uniform,IsHitTestVisible=false});
                var panel=new DockPanel();
                var legend=new TextBlock {Text=detected.DetectionMode + "\nGreen: included indoor area | Red: excluded area (including walls). Review before applying.",Margin=new Thickness(10),TextWrapping=TextWrapping.Wrap};
                DockPanel.SetDock(legend,Dock.Top);
                panel.Children.Add(legend);
                panel.Children.Add(grid);
                new Window {Owner=this,Title="Indoor detection",Width=900,Height=700,Content=panel}.Show();
            }
            catch(Exception ex)
            {
                MessageBox.Show(ex.Message,"AI detection",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally {BtnAiPreview.IsEnabled=true;}
        }
    }
}

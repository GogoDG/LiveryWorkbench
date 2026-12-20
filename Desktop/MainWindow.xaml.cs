using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveryWorkbench.Core;
using Microsoft.Win32;

namespace LiveryWorkbench.Desktop;

public partial class MainWindow : Window
{
    private sealed record Template(string Label, string Path);
    private readonly string templateDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LiveryWorkbench","Templates");
    private Fragment? fragment;
    private string? templatePath, imagePath;
    private BitmapSource? png;
    private bool ready, working;
    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(templateDir);
        ready=true; ReloadTemplates();
        Closing += (_,e)=> { if(working)e.Cancel=true; };
    }

    private void ReloadTemplates(string? selected=null)
    {
        var items=Directory.GetFiles(templateDir,"*.yft").OrderBy(p=>p).Select(p=>new Template(Path.GetFileNameWithoutExtension(p),p)).ToList();
        Templates.ItemsSource=items;
        if(selected!=null) Templates.SelectedItem=items.FirstOrDefault(x=>x.Path==selected);
    }

    private void Error(Exception e) { Status.Text="Operation failed: "+e.Message; MessageBox.Show(this,e.Message,"Livery Workbench",MessageBoxButton.OK,MessageBoxImage.Warning); }
    private void LoadTemplate(string path)
    {
        var resource=Fragment.Open(path);
        fragment=resource;templatePath=path;
        TemplateDetails.Text=Path.GetFileName(path)+"\n"+resource.Texture+"\nOriginal geometry and material data will be preserved.";
        try { TemplateDetails.Text += $"\nEmbedded name capacity: {resource.GetRenameCapacity()} characters."; }
        catch (InvalidDataException) { TemplateDetails.Text += "\nEmbedded name synchronization is unavailable for this template."; }
        Status.Text="Template ready.";
    }
    private void TemplateChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready||Templates.SelectedItem is not Template t)return;
        try{LoadTemplate(t.Path);}catch(Exception ex){fragment=null;templatePath=null;TemplateDetails.Text="No valid template selected";Error(ex);}
    }
    private string? PickTemplate()
    {
        var dialog=new OpenFileDialog{Filter="Vehicle fragments (*.yft)|*.yft",CheckFileExists=true};
        return dialog.ShowDialog(this)==true?dialog.FileName:null;
    }
    private void RegisterClick(object sender,RoutedEventArgs e)
    {
        var path=PickTemplate();if(path==null)return;
        try
        {
            _=Fragment.Open(path);
            var prompt=new Window{Owner=this,Width=420,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title="Register vehicle template",ResizeMode=ResizeMode.NoResize};
            var panel=new StackPanel{Margin=new Thickness(16)};
            panel.Children.Add(new TextBlock{Text="Template label (e.g. gbascanelli)"});
            var label=new TextBox{Text=Path.GetFileNameWithoutExtension(path),Margin=new Thickness(0,8,0,10)};
            panel.Children.Add(label);
            var button=new Button{Content="Register",IsDefault=true};button.Click+=(_,_)=>prompt.DialogResult=true;panel.Children.Add(button);
            prompt.Content=panel;
            if(prompt.ShowDialog()!=true)return;
            var name=label.Text.Trim();
            if(string.IsNullOrWhiteSpace(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith('.'))
                throw new ArgumentException("Enter a valid template label.");
            var target=Path.Combine(templateDir,name+".yft");
            File.Copy(path,target,false);
            ReloadTemplates(target);Status.Text="Vehicle template registered.";
        }
        catch(Exception ex){Error(ex);}
    }
    private void OpenTemplateClick(object sender,RoutedEventArgs e)
    {
        var path=PickTemplate();if(path==null)return;
        try{LoadTemplate(path);Templates.SelectedItem=null;}catch(Exception ex){Error(ex);}
    }
    private void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(Templates.SelectedItem is not Template t)return;
        if(MessageBox.Show(this,"Remove the stored template copy? Your original YFT will not be changed.","Remove template",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        try{File.Delete(t.Path);fragment=null;templatePath=null;TemplateDetails.Text="No template selected";ReloadTemplates();Status.Text="Template removed.";}catch(Exception ex){Error(ex);}
    }
    private void ChooseImageClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Filter="Textures (*.png;*.dds)|*.png;*.dds|PNG image (*.png)|*.png|DDS texture (*.dds)|*.dds",CheckFileExists=true};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            BitmapSource? source=null;
            if(Path.GetExtension(dialog.FileName).Equals(".png",StringComparison.OrdinalIgnoreCase))
            {
                using var file=File.OpenRead(dialog.FileName);
                var dec=new PngBitmapDecoder(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                source=dec.Frames[0];source.Freeze();
                if(source.PixelWidth>16384||source.PixelHeight>16384)throw new InvalidDataException("Image exceeds 16384 pixels.");
            }
            png=source;imagePath=dialog.FileName;Preview.Source=png;
            PreviewNote.Visibility=png==null?Visibility.Visible:Visibility.Collapsed;
            PreviewNote.Text="DDS selected; preview is available for PNG input.";
            ImageDetails.Text=Path.GetFileName(imagePath)+(png!=null?$" — {png.PixelWidth}×{png.PixelHeight}":" — DDS");
            OutputName.Text=Path.GetFileNameWithoutExtension(imagePath)+".yft";
            Status.Text="Replacement ready.";
        }
        catch(Exception ex){Error(ex);}
    }
    private void ExportClick(object sender,RoutedEventArgs e)
    {
        if(fragment==null){Status.Text="Choose a template first.";return;}
        var dialog=new SaveFileDialog{Filter="DDS texture (*.dds)|*.dds",DefaultExt=".dds",FileName=fragment.Texture.Name+".dds"};
        if(dialog.ShowDialog(this)!=true)return;
        try{File.WriteAllBytes(dialog.FileName,Dds.Wrap(fragment.Texture,fragment.GetTexture()));Status.Text="Original DXT5 texture exported.";}catch(Exception ex){Error(ex);}
    }
    private static byte[] RGBA(BitmapSource image,int w,int h)
    {
        if(image.PixelWidth!=w||image.PixelHeight!=h)
        {
            var scaled=new TransformedBitmap(image,new ScaleTransform((double)w/image.PixelWidth,(double)h/image.PixelHeight));
            image=scaled;
        }
        var rgba=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
        if(rgba.PixelWidth!=w||rgba.PixelHeight!=h)throw new InvalidDataException("Image resize did not achieve target dimensions.");
        var pixels=new byte[checked(w*h*4)];rgba.CopyPixels(pixels,w*4,0);
        for(int i=0;i<pixels.Length;i+=4)(pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
        return pixels;
    }
    private async void CreateClick(object sender,RoutedEventArgs e)
    {
        if(fragment==null||imagePath==null){Status.Text="Choose a vehicle template and a replacement texture.";return;}
        var f=fragment;var path=imagePath;var img=png;
        var slot=f.Texture;
        if(img!=null&&(img.PixelWidth!=slot.Width||img.PixelHeight!=slot.Height)&&AllowResize.IsChecked!=true)
        {Status.Text=$"PNG must be {slot.Width}×{slot.Height}. Enable resize to fit if you intend to change its dimensions.";return;}
        var name=OutputName.Text.Trim();
        if(string.IsNullOrWhiteSpace(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0){Status.Text="Enter a valid output filename.";return;}
        if(!name.EndsWith(".yft",StringComparison.OrdinalIgnoreCase))name+=".yft";
        var dialog=new SaveFileDialog{Filter="Vehicle livery (*.yft)|*.yft",DefaultExt=".yft",FileName=name,OverwritePrompt=false};
        if(dialog.ShowDialog(this)!=true)return;
        var output=dialog.FileName;var ddsPath=Path.ChangeExtension(output,".dds");bool also=SaveDds.IsChecked==true;
        if(File.Exists(output)||(also&&File.Exists(ddsPath))){Status.Text="An output file already exists. Choose a new name.";return;}
        string? textureName=SyncName.IsChecked==true?Path.GetFileNameWithoutExtension(output):null;
        try { if(textureName!=null)f.ValidateTextureName(textureName); }
        catch(Exception ex){Error(ex);return;}
        working=true;WorkArea.IsEnabled=false;Progress.Visibility=Visibility.Visible;Status.Text="Converting texture and writing verified YFT…";
        try
        {
            byte[]? rgba=img==null?null:RGBA(img,slot.Width,slot.Height);
            await Task.Run(()=>{
                var payload=rgba==null?Dds.Read(path,slot):Bc3.Encode(rgba,slot.Width,slot.Height,slot.Levels);
                f.Write(output,payload,textureName);
                if(also){using var stream=new FileStream(ddsPath,FileMode.CreateNew);stream.Write(Dds.Wrap(slot,payload));}
            });
            Status.Text="Created: "+output+(also?" (and DDS)":"")+$" — embedded texture: {textureName??slot.Name}";
        }
        catch(Exception ex){Error(ex);}
        finally{working=false;WorkArea.IsEnabled=true;Progress.Visibility=Visibility.Collapsed;}
    }
}

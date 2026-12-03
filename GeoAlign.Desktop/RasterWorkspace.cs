using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GeoAlign.Core;

namespace GeoAlign.Desktop;

/// <summary>Raster-only workspace. The existing vector workflow stays independent.</summary>
internal sealed class RasterWorkspace : Window
{
    private readonly bool _de;
    private readonly RasterGeoreferencing _backend;
    private readonly RasterCanvas _source, _reference;
    private readonly Button _openSource=new(),_openReference=new(),_calculate=new(),_export=new(),_remove=new(),_toggle=new(),_undo=new(),_cancel=new();
    private readonly ComboBox _mode=new(),_model=new();
    private readonly TextBox _target=new();
    private readonly TextBlock _status=new(),_sourceLabel=new(),_referenceLabel=new(),_rmse=new(),_instruction=new();
    private readonly ListBox _list=new();
    private readonly TextBlock _pointHeader=new();
    private readonly StackPanel _gcpControls=new();
    private readonly Border _refPanel;
    private readonly Grid _maps;
    private readonly List<Pair> _pairs=[];
    private Point2D? _pending;
    private RasterFit? _fit;
    private Pair[] _fitPairs=[];
    private CancellationTokenSource? _operation;
    private bool _busy,_closed;
    private int _nextId=1;
    private sealed class Pair(int id,RasterControlPoint point)
    { public int Id {get;}=id; public RasterControlPoint Point {get;}=point; public bool Active {get;set;}=true; }
    private string T(string de,string en)=>_de?de:en;
    private bool Align=>_mode.SelectedIndex!=1;
    private RasterModel Model=>_model.SelectedIndex==1?RasterModel.Polynomial2:RasterModel.Affine;

    public RasterWorkspace(bool german)
    {
        _de=german;
        _backend=new RasterGeoreferencing(Path.Combine(AppContext.BaseDirectory,"proj_data"));
        _source=new RasterCanvas(_backend,_de); _reference=new RasterCanvas(_backend,_de);
        Title=T("GeoAlign — Raster-Georeferenzierung","GeoAlign — Raster georeferencing");
        Width=1200;Height=830;MinWidth=860;MinHeight=620;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#1E1F22");
        _openSource.Content=T("Quelle öffnen…","Open source…"); _openReference.Content=T("Referenz öffnen…","Open reference…");
        _calculate.Content=T("Berechnen","Calculate");_calculate.Classes.Add("accent");_export.Content=T("GeoTIFF exportieren…","Export GeoTIFF…");
        _remove.Content=T("Punkt löschen","Remove point");_toggle.Content=T("Aktiv / inaktiv","Enable / disable");
        _undo.Content=T("Letzten Klick zurück","Undo last click");_cancel.Content=T("Abbrechen","Cancel");
        _mode.ItemsSource=new[]{T("Georeferenzieren","Georeference"),T("Raster umprojizieren","Reproject raster")};_mode.SelectedIndex=0;
        _model.ItemsSource=new[]{T("Affin (≥5 Punkte)","Affine (≥5 points)"),T("Polynomial 2 (≥7 Punkte)","Polynomial 2 (≥7 points)")};_model.SelectedIndex=0;
        _target.Width=170;_target.Watermark="EPSG:32632";
        _sourceLabel.Text=T("Keine Quelle geladen","No source loaded");_referenceLabel.Text=T("Keine Referenz geladen","No reference loaded");
        _sourceLabel.TextWrapping=_referenceLabel.TextWrapping=TextWrapping.Wrap;
        _status.TextWrapping=TextWrapping.Wrap;_instruction.TextWrapping=TextWrapping.Wrap;
        _rmse.FontWeight=FontWeight.SemiBold;
        _gcpControls.Orientation=Orientation.Horizontal;_gcpControls.Spacing=8;
        _gcpControls.Children.Add(new TextBlock{Text=T("Modell:","Model:"),VerticalAlignment=VerticalAlignment.Center});_gcpControls.Children.Add(_model);
        var toolbar=new WrapPanel{Orientation=Orientation.Horizontal};
        void Tool(Control c){c.Margin=new Thickness(0,0,8,6);toolbar.Children.Add(c);}
        Tool(_mode);Tool(_gcpControls);
        Tool(new TextBlock{Text=T("Ziel-CRS:","Target CRS:"),VerticalAlignment=VerticalAlignment.Center});Tool(_target);
        Tool(_calculate);Tool(_export);Tool(_cancel);
        var reset=new Button{Content=T("Ansichten zurücksetzen","Reset views")};reset.Click+=(_,_)=>{_source.Reset();_reference.Reset();};
        var hint=new StackPanel{Spacing=5};hint.Children.Add(toolbar);hint.Children.Add(_instruction);
        var nav=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};nav.Children.Add(reset);nav.Children.Add(_undo);nav.Children.Add(_toggle);nav.Children.Add(_remove);
        hint.Children.Add(nav);
        _maps=new Grid{ColumnDefinitions=new ColumnDefinitions("*,8,*")};
        var sourcePanel=MakePanel(T("QUELLE","SOURCE"),_openSource,_sourceLabel,_source);
        _refPanel=MakePanel(T("REFERENZ","REFERENCE"),_openReference,_referenceLabel,_reference);
        Grid.SetColumn(sourcePanel,0);Grid.SetColumn(_refPanel,2);_maps.Children.Add(sourcePanel);_maps.Children.Add(_refPanel);
        _list.Height=136;_list.FontFamily=new FontFamily("Consolas, Menlo, monospace");
        var footer=new StackPanel{Spacing=6,Margin=new Thickness(0,8,0,0)};
        _pointHeader.Text=T("Passpunkte · Quelle (Pixel) → Referenz (Kartenkoordinaten) · Restklaffung","Control points · Source (pixel) → Reference (map coordinates) · Residual");
        _pointHeader.FontSize=12;footer.Children.Add(_pointHeader);
        footer.Children.Add(_list);footer.Children.Add(_rmse);footer.Children.Add(_status);
        var layout=new DockPanel{Margin=new Thickness(14),LastChildFill=true};DockPanel.SetDock(hint,Dock.Top);DockPanel.SetDock(footer,Dock.Bottom);
        layout.Children.Add(hint);layout.Children.Add(footer);layout.Children.Add(_maps);Content=layout;
        _openSource.Click+=async(_,_)=>await OpenAsync(true);_openReference.Click+=async(_,_)=>await OpenAsync(false);
        _calculate.Click+=async(_,_)=>await CalculateAsync();_export.Click+=async(_,_)=>await ExportAsync();
        _cancel.Click+=(_,_)=>_operation?.Cancel();
        _mode.SelectionChanged+=(_,_)=>{_pending=null;InvalidateFit();if(!Align&&_source.Raster?.Epsg is { } epsg)_target.Text=epsg; else if(Align) SetTargetFromReference(); Refresh();};
        _model.SelectionChanged+=(_,_)=>{InvalidateFit();Refresh();};
        _target.TextChanged+=(_,_)=>{InvalidateFit();Refresh();};
        _source.PixelSelected+=p=>{if(!_busy&&Align&&_pairs.Count<128&&_reference.Raster?.IsGeoreferenced==true){_pending=p;Refresh();}};
        _reference.PixelSelected+=p=>{if(!_busy&&Align&&_pending is { } s){_pairs.Add(new Pair(_nextId++,new RasterControlPoint(s,p)));_pending=null;InvalidateFit();Refresh();}};
        _source.PreviewFailed+=msg=>SetStatus(msg,true);_reference.PreviewFailed+=msg=>SetStatus(msg,true);
        _remove.Click+=(_,_)=>{if(_list.SelectedIndex is var i&&i>=0&&i<_pairs.Count){_pairs.RemoveAt(i);InvalidateFit();Refresh();}};
        _toggle.Click+=(_,_)=>{if(_list.SelectedIndex is var i&&i>=0&&i<_pairs.Count){_pairs[i].Active=!_pairs[i].Active;InvalidateFit();Refresh();}};
        _undo.Click+=(_,_)=>{if(_pending is not null)_pending=null;else if(_pairs.Count>0){_pairs.RemoveAt(_pairs.Count-1);InvalidateFit();}Refresh();};
        _list.SelectionChanged+=(_,_)=>UpdateButtons();
        Closing+=(_,e)=>{if(_busy){e.Cancel=true;_operation?.Cancel();SetStatus(T("Vorgang wird abgebrochen. Danach Fenster schließen.","Cancelling operation. Close the window afterwards."));}};
        Closed+=(_,_)=>{_closed=true;_operation?.Cancel();_source.Dispose();_reference.Dispose();};
        SetStatus(T("Für Rasterfunktionen werden GDAL-Kommandozeilenwerkzeuge benötigt. Vektorfunktionen bleiben unverändert.","Raster operations require GDAL command-line tools. Vector functions are unchanged."));
        Refresh();
    }

    private static Border MakePanel(string title,Button open,TextBlock details,RasterCanvas canvas)
    {
        var header=new DockPanel{LastChildFill=true,Margin=new Thickness(8)};
        DockPanel.SetDock(open,Dock.Right);header.Children.Add(open);
        var labels=new StackPanel{Spacing=2};labels.Children.Add(new TextBlock{Text=title,FontWeight=FontWeight.SemiBold,FontSize=12});labels.Children.Add(details);header.Children.Add(labels);
        var dock=new DockPanel{LastChildFill=true};DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);dock.Children.Add(canvas);
        return new Border{Background=Brush.Parse("#2B2D30"),BorderBrush=Brush.Parse("#3F4247"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),ClipToBounds=true,Child=dock};
    }

    private void SetStatus(string message,bool error=false,bool success=false)
    {if(_closed)return;_status.Text=message.Length>550?message[..550]+"…":message;_status.Foreground=Brush.Parse(error?"#FF8D8D":success?"#78DBA5":"#C5CAD3");}
    private void InvalidateFit(){_fit=null;_fitPairs=[];_reprojectionValidated=false;}
    private void ClearPairs(){_pending=null;_pairs.Clear();_nextId=1;InvalidateFit();}
    private void SetTargetFromReference(){_target.Text=_reference.Raster?.Epsg??"";}
    private string? EffectiveTarget()=>!string.IsNullOrWhiteSpace(_target.Text)?_target.Text.Trim():Align?_reference.Raster?.Wkt:null;
    private string Unit()
    {
        var reference=_reference.Raster;
        if(reference?.Wkt is null)return T("Einheit unbekannt","unit unknown");
        try{return CrsMetadata.GetCoordinateUnit(reference.Wkt,Path.Combine(AppContext.BaseDirectory,"proj_data"))?.Symbol??T("Einheit unbekannt","unit unknown");}
        catch{return T("Einheit unbekannt","unit unknown");}
    }
    private static string F(double value)=>value.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture);
    private void Refresh()
    {
        _refPanel.IsVisible=Align;Grid.SetColumnSpan(_maps.Children[0],Align?1:3);
        _gcpControls.IsVisible=Align;_list.IsVisible=Align;_pointHeader.IsVisible=Align;_rmse.IsVisible=Align;
        _source.CanSelect=Align&&!_busy;_reference.CanSelect=Align&&!_busy;
        _instruction.Text=!Align?T("Georeferenziertes TIFF öffnen, Ziel-EPSG angeben und berechnen/exportieren.","Open a georeferenced TIFF, enter the target EPSG and calculate/export."):
            _pending is not null?T("Jetzt denselben Punkt rechts in der Referenz anklicken. Mausrad: Zoom · Ziehen: Verschieben.","Now click the same point in the reference on the right. Scroll: zoom · Drag: pan."):
            T("Links einen Passpunkt anklicken, danach rechts die entsprechende Stelle. Mausrad: Zoom · Ziehen: Verschieben.","Click a control point on the left, then the matching location on the right. Scroll: zoom · Drag: pan.");
        var markers=_pairs.Select(p=>(p.Point.SourcePixel,p.Id.ToString(),p.Active)).ToList();
        if(_pending is { } pending)markers.Add((pending,"?",true));
        _source.SetMarkers(markers);_reference.SetMarkers(_pairs.Select(p=>(p.Point.ReferencePixel,p.Id.ToString(),p.Active)).ToArray());
        var selected=_list.SelectedIndex;
        var unit=_fit is not null?Unit():"";
        _list.ItemsSource=_pairs.Select(p=>{
            var mp=_reference.Raster!.ToMap(p.Point.ReferencePixel);var index=Array.IndexOf(_fitPairs,p);
            var residual=_fit is not null&&index>=0?F(_fit.Residuals[index])+" "+unit:"—";
            return $"{(p.Active?"[✓]":"[–]")} {p.Id:00}   {p.Point.SourcePixel.X:0.00}, {p.Point.SourcePixel.Y:0.00}  →  {mp.X:0.00}, {mp.Y:0.00}   |   {residual}";
        }).ToArray();
        if(selected>=0&&selected<_pairs.Count)_list.SelectedIndex=selected;
        _rmse.Text=_fit is not null?$"RMSE: {F(_fit.Rmse)} {unit} · {_fitPairs.Length} {T("aktive Passpunkte","active control points")}":$"{_pairs.Count(p=>p.Active)} / {_pairs.Count} {T("aktive Passpunkte","active control points")} · RMSE: —";
        UpdateButtons();
    }
    private bool _reprojectionValidated;
    private void UpdateButtons()
    {
        _openSource.IsEnabled=!_busy;_openReference.IsEnabled=!_busy&&Align;_mode.IsEnabled=!_busy;_model.IsEnabled=!_busy;_target.IsEnabled=!_busy;
        _calculate.IsEnabled=!_busy&&_pending is null&&_source.Raster is not null&&(!Align||_reference.Raster is not null);
        _export.IsEnabled=!_busy&&_pending is null&&(Align?_fit is not null:_reprojectionValidated)&&EffectiveTarget() is not null;
        _remove.IsEnabled=_toggle.IsEnabled=!_busy&&Align&&_list.SelectedIndex>=0;
        _undo.IsEnabled=!_busy&&Align&&(_pending is not null||_pairs.Count>0);_cancel.IsEnabled=_busy;
        _undo.IsVisible=_toggle.IsVisible=_remove.IsVisible=Align;
    }
    private async Task RunAsync(Func<CancellationToken,Task> action)
    {
        if(_busy||_closed)return;_busy=true;_operation=new CancellationTokenSource();Refresh();
        try{await action(_operation.Token);}
        catch(OperationCanceledException){SetStatus(T("Abgebrochen.","Cancelled."));}
        catch(Exception ex){SetStatus(ex.GetBaseException().Message,true);}
        finally{_operation.Dispose();_operation=null;_busy=false;if(!_closed)Refresh();}
    }
    private static readonly FilePickerFileType Tiff=new("TIFF / GeoTIFF"){Patterns=["*.tif","*.tiff","*.TIF","*.TIFF"]};
    private async Task OpenAsync(bool source)
    {
        if(_busy)return;
        IReadOnlyList<IStorageFile> files;
        try { files=await StorageProvider.OpenFilePickerAsync(new(){Title=source?T("Quellraster öffnen","Open source raster"):T("Referenzraster öffnen","Open reference raster"),AllowMultiple=false,FileTypeFilter=[Tiff]}); } catch(Exception ex) { SetStatus(ex.GetBaseException().Message,true); return; }
        var path=files.FirstOrDefault()?.TryGetLocalPath();if(path is null)return;
        await RunAsync(async token=>{
            SetStatus(T("Rastermetadaten werden gelesen…","Reading raster metadata…"));var r=await _backend.ReadAsync(path,token);
            if(!source&&!r.IsGeoreferenced)throw new InvalidDataException(T("Referenzraster benötigt ein CRS und eine gültige Georeferenzierung.","Reference raster needs a CRS and valid georeferencing."));
            if(!source) _=CrsMetadata.GetCoordinateUnit(r.Wkt,Path.Combine(AppContext.BaseDirectory,"proj_data"));
            ClearPairs();_reprojectionValidated=false;
            var desc=$"{Path.GetFileName(r.Path)} · {r.Width} × {r.Height}\n{r.Epsg??(r.Wkt is not null?T("CRS vorhanden","CRS defined"):T("CRS unbekannt","CRS unknown"))}";
            if(source){_source.SetRaster(r);_sourceLabel.Text=desc;if(!Align)_target.Text=r.Epsg??"";}
            else{_reference.SetRaster(r);_referenceLabel.Text=desc;SetTargetFromReference();}
            SetStatus(T("Raster geladen. Wähle die passenden Passpunkte.","Raster loaded. Select matching control points."),success:true);
        });
    }
    private async Task CalculateAsync()
    {
        InvalidateFit();_reprojectionValidated=false;
        await RunAsync(async token=>{
            var s=_source.Raster??throw new InvalidOperationException("Load a source raster.");
            var target=EffectiveTarget()??throw new InvalidOperationException(T("Ziel-CRS fehlt.","Target CRS is missing."));
            // Validate user input before giving it to GDAL; custom target definitions are not free-form commands.
            if(!string.IsNullOrWhiteSpace(_target.Text)&&(!target.StartsWith("EPSG:",StringComparison.OrdinalIgnoreCase)||!int.TryParse(target.AsSpan(5),out var code)||code<=0))
                throw new InvalidDataException(T("Ziel-CRS als EPSG:Nummer eingeben.","Enter target CRS as EPSG:number."));
            if(!Align)
            {
                if(!s.IsGeoreferenced)throw new InvalidOperationException(T("Das Quellraster ist nicht georeferenziert.","Source raster is not georeferenced."));
                // Verify CRS through existing PROJ metadata API; actual raster grid validated during export.
                if(CrsMetadata.GetCoordinateUnit(target,Path.Combine(AppContext.BaseDirectory,"proj_data")) is null)throw new InvalidDataException("Unsupported target CRS.");
                _reprojectionValidated=true;SetStatus(T("CRS geprüft. Bereit zum Umprojizieren und Exportieren.","CRS validated. Ready to reproject and export."),success:true);return;
            }
            var r=_reference.Raster??throw new InvalidOperationException("Load a reference raster.");
            if(CrsMetadata.GetCoordinateUnit(target,Path.Combine(AppContext.BaseDirectory,"proj_data")) is null)throw new InvalidDataException("Unsupported target CRS.");
            var active=_pairs.Where(p=>p.Active).ToArray();
            SetStatus(T("Transformation wird berechnet…","Calculating transformation…"));
            var fit=await _backend.FitAsync(s,r,active.Select(p=>p.Point).ToArray(),Model,token);
            _fitPairs=active;_fit=fit;
            SetStatus(T("Berechnet. RMSE bezieht sich auf das Referenz-CRS. Ergebnis nach Export visuell kontrollieren.","Calculated. RMSE uses reference CRS units. Inspect the exported raster visually."),success:true);
        });
    }
    private async Task ExportAsync()
    {
        if(_busy)return;
        IStorageFile? file;
        try { file=await StorageProvider.SaveFilePickerAsync(new(){Title=T("GeoTIFF speichern","Save GeoTIFF"),SuggestedFileName="Georeferenced.tif",DefaultExtension="tif",FileTypeChoices=[Tiff]}); } catch(Exception ex) { SetStatus(ex.GetBaseException().Message,true); return; }
        var path=file?.TryGetLocalPath();if(path is null)return;
        await RunAsync(async token=>{
            var s=_source.Raster??throw new InvalidOperationException("Load a source raster.");
            var target=EffectiveTarget()??throw new InvalidOperationException("Target CRS is missing.");
            if(Align&&_fit is null || !Align&&!_reprojectionValidated)throw new InvalidOperationException("Calculate first.");
            SetStatus(T("GeoTIFF wird erstellt…","Creating GeoTIFF…"));
            await _backend.ExportAsync(s,path,target,Align?_reference.Raster:null,Align?_fitPairs.Select(p=>p.Point).ToArray():null,Model,token);
            SetStatus(T($"Gespeichert: {path} · In ArcGIS visuell kontrollieren.",$"Saved: {path} · Inspect visually in ArcGIS."),success:true);
        });
    }
}

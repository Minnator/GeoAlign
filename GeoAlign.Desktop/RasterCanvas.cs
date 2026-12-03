using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GeoAlign.Core;

namespace GeoAlign.Desktop;

/// <summary>Raster view using native pixel/line coordinates, with on-demand high-resolution crops.</summary>
internal sealed class RasterCanvas : Control, IDisposable
{
    private readonly RasterGeoreferencing _backend;
    private readonly bool _german;
    private readonly IPen _cross = new Pen(Brush.Parse("#FFBF66"), 2);
    private readonly IPen _shadow = new Pen(Brushes.Black, 4);
    private Bitmap? _bitmap;
    private RasterWindow _region;
    private CancellationTokenSource? _previewCancellation;
    private double _zoom = 1, _cx, _cy;
    private IPointer? _pointer;
    private Point _press, _last;
    private bool _dragged, _disposed, _loading;
    private string? _error;
    private IReadOnlyList<(Point2D Pixel, string Label, bool Active)> _markers = [];
    public RasterInfo? Raster { get; private set; }
    public bool CanSelect { get; set; } = true;
    public event Action<Point2D>? PixelSelected;
    public event Action<string>? PreviewFailed;

    public RasterCanvas(RasterGeoreferencing backend, bool german)
    {
        _backend = backend; _german = german;
        ClipToBounds = true;
        MinHeight = 180;
        SizeChanged += (_, _) => { if (Raster is not null) QueuePreview(); };
    }

    public void SetRaster(RasterInfo? raster)
    {
        _previewCancellation?.Cancel();
        _bitmap?.Dispose(); _bitmap = null;
        Raster = raster; _markers = []; _error = null;
        Reset();
    }

    public void SetMarkers(IReadOnlyList<(Point2D Pixel, string Label, bool Active)> markers)
    { _markers = markers; InvalidateVisual(); }

    public void Reset()
    {
        _zoom=1; _cx=(Raster?.Width??0)/2.0; _cy=(Raster?.Height??0)/2.0;
        InvalidateVisual(); QueuePreview();
    }

    private double Scale => Raster is { } r && Bounds.Width > 1 && Bounds.Height > 1
        ? Math.Min(Bounds.Width/r.Width, Bounds.Height/r.Height)*_zoom : 0;
    private Point Screen(Point2D p) => new(Bounds.Width/2+(p.X-_cx)*Scale,Bounds.Height/2+(p.Y-_cy)*Scale);
    private Point2D Pixel(Point p) => new(_cx+(p.X-Bounds.Width/2)/Scale,_cy+(p.Y-Bounds.Height/2)/Scale);

    private void ClampCenter()
    {
        if(Raster is not { } r || Scale<=0) return;
        var halfW=Bounds.Width/(2*Scale); var halfH=Bounds.Height/(2*Scale);
        _cx=halfW>=r.Width/2.0?r.Width/2.0:Math.Clamp(_cx,halfW,r.Width-halfW);
        _cy=halfH>=r.Height/2.0?r.Height/2.0:Math.Clamp(_cy,halfH,r.Height-halfH);
    }

    private async void QueuePreview()
    {
        _previewCancellation?.Cancel();
        if(_disposed || Raster is not { } r || Scale<=0) return;
        var cts=new CancellationTokenSource(); _previewCancellation=cts;
        _loading=true; _error=null; InvalidateVisual();
        try
        {
            await Task.Delay(130,cts.Token); // coalesce scroll/resize events
            ClampCenter();
            var a=Pixel(new Point(0,0)); var b=Pixel(new Point(Bounds.Width,Bounds.Height));
            var x=Math.Clamp((int)Math.Floor(a.X),0,r.Width-1);
            var y=Math.Clamp((int)Math.Floor(a.Y),0,r.Height-1);
            var right=Math.Clamp((int)Math.Ceiling(b.X),x+1,r.Width);
            var bottom=Math.Clamp((int)Math.Ceiling(b.Y),y+1,r.Height);
            var region=new RasterWindow(x,y,right-x,bottom-y);
            var bytes=await _backend.PreviewAsync(r,region,1600,cts.Token);
            if(_disposed || cts.IsCancellationRequested || !ReferenceEquals(_previewCancellation,cts)) return;
            using var stream=new MemoryStream(bytes);
            var bitmap=new Bitmap(stream);
            var old=_bitmap; _bitmap=bitmap; _region=region; old?.Dispose();
        }
        catch(OperationCanceledException) when(cts.IsCancellationRequested) { }
        catch(Exception ex)
        {
            if(!_disposed && ReferenceEquals(_previewCancellation,cts))
            { _error=ex.GetBaseException().Message; PreviewFailed?.Invoke(_error); }
        }
        finally
        {
            if(ReferenceEquals(_previewCancellation,cts))
            { _previewCancellation=null; _loading=false; if(!_disposed) InvalidateVisual(); }
            cts.Dispose();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if(Raster is null || Scale<=0 || e.Delta.Y==0 || _pointer is not null) return;
        var mouse=e.GetPosition(this); var pixel=Pixel(mouse);
        // Limit zoom to 8 device-independent pixels per source pixel (at least full view).
        var baseScale=Scale/_zoom; var max=Math.Max(1,8/baseScale);
        _zoom=Math.Clamp(_zoom*Math.Pow(1.35,e.Delta.Y),1,max);
        _cx=pixel.X-(mouse.X-Bounds.Width/2)/Scale;
        _cy=pixel.Y-(mouse.Y-Bounds.Height/2)/Scale;
        ClampCenter(); InvalidateVisual(); QueuePreview(); e.Handled=true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if(Raster is null || Scale<=0 || _pointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pointer=e.Pointer; _press=_last=e.GetPosition(this); _dragged=false;
        e.Pointer.Capture(this); e.Handled=true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if(e.Pointer!=_pointer || Scale<=0) return;
        var p=e.GetPosition(this);
        if(!_dragged && Math.Abs(p.X-_press.X)+Math.Abs(p.Y-_press.Y)<5) return;
        _dragged=true; _cx-=(p.X-_last.X)/Scale; _cy-=(p.Y-_last.Y)/Scale; _last=p;
        ClampCenter(); InvalidateVisual(); e.Handled=true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(e.Pointer!=_pointer) return;
        var p=e.GetPosition(this); var dragged=_dragged; _pointer=null;
        e.Pointer.Capture(null);
        if(dragged) QueuePreview();
        else if(CanSelect && !_loading && _error is null && _bitmap is not null && Scale>0 && Raster is { } r)
        {
            var pixel=Pixel(p);
            if(r.Contains(pixel) && pixel.X>=_region.X && pixel.Y>=_region.Y &&
               pixel.X<_region.X+_region.Width && pixel.Y<_region.Y+_region.Height)
                PixelSelected?.Invoke(pixel);
        }
        e.Handled=true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if(e.Pointer!=_pointer) return;
        _pointer=null; if(_dragged) QueuePreview();
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var area=new Rect(0,0,Bounds.Width,Bounds.Height);
        ctx.DrawRectangle(Brush.Parse("#25272A"),null,area);
        if(Raster is null || Scale<=0)
        { DrawText(ctx,_german?"TIFF öffnen":"Open a TIFF",new Point(12,12),Brushes.LightGray); return; }
        using(ctx.PushClip(area))
        {
            if(_bitmap is not null)
            {
                var origin=Screen(new Point2D(_region.X,_region.Y));
                ctx.DrawImage(_bitmap,new Rect(_bitmap.Size),new Rect(origin.X,origin.Y,_region.Width*Scale,_region.Height*Scale));
            }
            foreach(var m in _markers)
            {
                var p=Screen(m.Pixel);
                if(!area.Contains(p)) continue;
                var pen=m.Active?_cross:new Pen(Brushes.Gray,2);
                var a=new Point(p.X-7,p.Y); var b=new Point(p.X+7,p.Y);
                var c=new Point(p.X,p.Y-7); var d=new Point(p.X,p.Y+7);
                ctx.DrawLine(_shadow,a,b);ctx.DrawLine(_shadow,c,d);ctx.DrawLine(pen,a,b);ctx.DrawLine(pen,c,d);
                DrawText(ctx,m.Label,new Point(p.X+8,p.Y-16),m.Active?Brushes.White:Brushes.LightGray,true);
            }
            if(_loading || _error is not null)
                DrawText(ctx,_loading?(_german?"Vorschau lädt…":"Loading preview…"):(_german?"Vorschau fehlgeschlagen":"Preview failed"),new Point(8,8),Brushes.White,true);
        }
    }

    private static void DrawText(DrawingContext ctx,string text,Point at,IBrush brush,bool background=false)
    {
        var f=new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Typeface.Default,12,brush);
        if(background) ctx.DrawRectangle(Brush.Parse("#25272A"),null,new Rect(at.X-2,at.Y-1,f.Width+4,f.Height+2));
        ctx.DrawText(f,at);
    }

    public void Dispose()
    {
        _disposed=true; _previewCancellation?.Cancel(); _bitmap?.Dispose(); _bitmap=null;
    }
}

using Amusing.Shared;
using SkiaSharp;
namespace Amusing.Mijn.Services;

public sealed record ChoirImageData(byte[] Bytes,string ContentType);
public static class ChoirImageProcessor
{
    public const int PhotoLimit=LegacyChoirImage.MaxStoredBytes, LogoLimit=8*1024*1024;
    public static bool IsKind(string kind)=>kind is "foto" or "logo";
    public static int Limit(string kind)=>kind=="logo"?LogoLimit:PhotoLimit;
    public static string SizeMessage(long bytes,string kind,string language="nl")
    {
        return UiText.Format("ImageFileTooLarge",language,bytes,bytes/1_000_000d,bytes/1048576d,UiText.Get(kind=="logo"?"ImageKindLogo":"ImageKindPhoto",language),Limit(kind),kind=="logo"?8:16);
    }
    private static InvalidDataException Invalid(string message)
    {
        var error=new InvalidDataException(message);error.Data["UserMessage"]=message;return error;
    }
    public static ChoirImageData Prepare(byte[] bytes,string kind,string language="nl")
    {
        if(!IsKind(kind) || bytes.Length==0) throw Invalid(UiText.Get("ImageEmpty",language));
        if(bytes.Length>Limit(kind)) throw Invalid(SizeMessage(bytes.Length,kind,language));
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data);
        if(codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp) || codec.FrameCount>1) throw Invalid(UiText.Get("ImageUnreadable",language));
        int w=codec.Info.Width,h=codec.Info.Height;
        if(w<=0 || h<=0) throw Invalid(UiText.Get("ImageInvalidDimensions",language));
        if((long)w*h>25_000_000)
        {
            double scale=Math.Min(Math.Sqrt(25_000_000d/((long)w*h)),12000d/Math.Max(w,h));
            int suggestedW=Math.Max(1,(int)(w*scale)),suggestedH=Math.Max(1,(int)(h*scale));
            throw Invalid(UiText.Format("ImageTooManyPixels",language,(long)w*h,w,h,suggestedW,suggestedH));
        }
        if(w>12000 || h>12000) throw Invalid(UiText.Format("ImageSideTooLong",language,w,h));
        using var bitmap=new SKBitmap(new SKImageInfo(w,h,SKColorType.Rgba8888,SKAlphaType.Premul));
        if(codec.GetPixels(bitmap.Info,bitmap.GetPixels())!=SKCodecResult.Success) throw Invalid(UiText.Get("ImageCorrupt",language));
        bool swapped=codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int orientedW=swapped?h:w,orientedH=swapped?w:h,max=kind=="logo"?1024:2560;
        double ratio=Math.Min(1,(double)max/Math.Max(orientedW,orientedH));
        int width=Math.Max(1,(int)Math.Round(orientedW*ratio)),height=Math.Max(1,(int)Math.Round(orientedH*ratio));
        using var output=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Premul);
        using(var canvas=new SKCanvas(output))
        {
            canvas.Clear(kind=="logo"?SKColors.Transparent:SKColors.White);
            canvas.Scale((float)width/orientedW,(float)height/orientedH);
            switch(codec.EncodedOrigin)
            {
                case SKEncodedOrigin.TopRight: canvas.Translate(w,0);canvas.Scale(-1,1);break;
                case SKEncodedOrigin.BottomRight: canvas.Translate(w,h);canvas.RotateDegrees(180);break;
                case SKEncodedOrigin.BottomLeft: canvas.Translate(0,h);canvas.Scale(1,-1);break;
                case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90);canvas.Scale(1,-1);break;
                case SKEncodedOrigin.RightTop: canvas.Translate(h,0);canvas.RotateDegrees(90);break;
                case SKEncodedOrigin.RightBottom: canvas.Translate(h,w);canvas.RotateDegrees(90);canvas.Scale(-1,1);break;
                case SKEncodedOrigin.LeftBottom: canvas.Translate(0,w);canvas.RotateDegrees(270);break;
            }
            using var image=SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image,new SKRect(0,0,w,h),new SKSamplingOptions(SKFilterMode.Linear));
        }
        using var normalized=SKImage.FromBitmap(output);
        using var encoded=normalized.Encode(kind=="logo"?SKEncodedImageFormat.Png:SKEncodedImageFormat.Jpeg,90);
        if(encoded is null || encoded.Size>12*1024*1024) throw Invalid(UiText.Get("ImageOutputTooLarge",language));
        return new(encoded.ToArray(),kind=="logo"?"image/png":"image/jpeg");
    }
    public static ChoirImageData? ReadLegacy(byte[]? stored) =>
        LegacyChoirImage.Read(stored, maxPixels: 25_000_000) is { } image ? new(image.Bytes, image.ContentType) : null;
}

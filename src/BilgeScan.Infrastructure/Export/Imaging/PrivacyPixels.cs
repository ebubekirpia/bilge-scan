using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export.Imaging;

// New pixels only. No metadata, hidden original or overlay. Mask is applied last
// and first so overlapping visual effects cannot sample or spread hidden pixels.
internal static class PrivacyPixels
{
    public static PixelBuffer Apply(PixelBuffer source, IReadOnlyList<PrivacyRegion> regions, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (regions.Count is < 1 or > 100 || regions.Any(r => !r.IsValid))
            throw new ArgumentException("Invalid privacy regions.", nameof(regions));
        var w = source.Width; var h = source.Height; var ch = source.Channels;
        var data = source.Data.ToArray();
        foreach (var region in regions.Where(r => r.Mode == PrivacyMode.Mask).Concat(regions.Where(r => r.Mode != PrivacyMode.Mask)).Concat(regions.Where(r => r.Mode == PrivacyMode.Mask)))
        {
            token.ThrowIfCancellationRequested();
            int l = (int)Math.Floor(region.Left*w), t = (int)Math.Floor(region.Top*h);
            int r = (int)Math.Ceiling(region.Right*w), b = (int)Math.Ceiling(region.Bottom*h);
            l=Math.Clamp(l,0,w-1); t=Math.Clamp(t,0,h-1);
            r=Math.Clamp(r,l+1,w); b=Math.Clamp(b,t+1,h);
            if (region.Mode == PrivacyMode.Mask)
            {
                for(int y=t;y<b;y++)
                {
                    token.ThrowIfCancellationRequested();
                    Array.Clear(data,(y*w+l)*ch,(r-l)*ch);
                }
                continue;
            }
            // Block averaging is linear in the selected area. Blur uses a
            // separable, clamped moving average; never sample outside the region.
            int size=Math.Clamp(Math.Min(r-l,b-t)/9,3,64);
            if(region.Mode == PrivacyMode.Pixelate)
            {
                var sum=new long[3];
                for(int y=t;y<b;y+=size)
                {
                    token.ThrowIfCancellationRequested();
                    for(int x=l;x<r;x+=size)
                    {
                        Array.Clear(sum);
                        int ex=Math.Min(x+size,r),ey=Math.Min(y+size,b);
                        int count=(ex-x)*(ey-y);
                        for(int yy=y;yy<ey;yy++)
                        for(int xx=x;xx<ex;xx++)
                        for(int c=0;c<ch;c++)sum[c]+=data[(yy*w+xx)*ch+c];
                        for(int yy=y;yy<ey;yy++)
                        for(int xx=x;xx<ex;xx++)
                        for(int c=0;c<ch;c++)data[(yy*w+xx)*ch+c]=(byte)(sum[c]/count);
                    }
                }
                continue;
            }
            int rw=r-l,rh=b-t,radius=size;
            var temp=new byte[checked(rw*rh*ch)];
            for(int y=0;y<rh;y++)
            {
                token.ThrowIfCancellationRequested();
                for(int c=0;c<ch;c++)
                {
                    int sum=0, n=radius*2+1;
                    int Sample(int x)=>data[((t+y)*w+l+Math.Clamp(x,0,rw-1))*ch+c];
                    for(int x=-radius;x<=radius;x++)sum+=Sample(x);
                    for(int x=0;x<rw;x++)
                    {
                        temp[(y*rw+x)*ch+c]=(byte)(sum/n);
                        sum+=Sample(x+radius+1)-Sample(x-radius);
                    }
                }
            }
            for(int x=0;x<rw;x++)
            {
                token.ThrowIfCancellationRequested();
                for(int c=0;c<ch;c++)
                {
                    int sum=0,n=radius*2+1;
                    int Sample(int y)=>temp[(Math.Clamp(y,0,rh-1)*rw+x)*ch+c];
                    for(int y=-radius;y<=radius;y++)sum+=Sample(y);
                    for(int y=0;y<rh;y++)
                    {
                        data[((t+y)*w+l+x)*ch+c]=(byte)(sum/n);
                        sum+=Sample(y+radius+1)-Sample(y-radius);
                    }
                }
            }
        }
        return new PixelBuffer(data,w,h,ch);
    }

    internal static byte[] AsRgb(PixelBuffer pixels)
    {
        if(pixels.Channels==3)return pixels.Data;
        var rgb=new byte[checked(pixels.Width*pixels.Height*3)];
        for(int i=0;i<pixels.Data.Length;i++)
            rgb[3*i]=rgb[3*i+1]=rgb[3*i+2]=pixels.Data[i];
        return rgb;
    }
}

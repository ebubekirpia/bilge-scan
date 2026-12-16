using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export.Imaging;

// Conservative second opinion for colored, small or partly obscured document boundaries.
// Gradient-direction Hough voting limits candidates to actual long straight edges.
internal static class DocumentEdgeProposal
{
    private readonly record struct Line(int Angle, double Rho, int Votes);
    private readonly record struct P(double X, double Y);
    private readonly record struct Pair(Line A, Line B);
    private readonly record struct Candidate(DocumentQuad Quad, double Score, double Area);
    private readonly record struct EdgeSupport(double Fraction, bool MiddleGap, bool EndsSupported);

    public static DocumentQuad? Detect(PixelBuffer source, CancellationToken token)
    {
        var image = PixelOps.ScaleToMax(source, 480);
        var w = image.Width; var h = image.Height; var ch = image.Channels;
        if (w < 40 || h < 40) return null;
        var radius = (int)Math.Ceiling(Math.Sqrt(w*w + h*h));
        var bins = radius + 2; // signed rho in two-pixel bins
        const int angles = 180;
        var votes = new int[angles * bins];
        var cos = new double[angles]; var sin = new double[angles];
        for (int a = 0; a < angles; a++) { cos[a] = Math.Cos(a*Math.PI/180); sin[a] = Math.Sin(a*Math.PI/180); }
        // Only strong local color gradients vote, even when luminance is similar.
        for (int y = 2; y < h-2; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 2; x < w-2; x++)
            {
                int j = (y*w+x)*ch, gx = 0, gy = 0, strength = 0;
                for (int c=0;c<ch;c++)
                {
                    var dx = image.Data[j+2*ch+c]-image.Data[j-2*ch+c];
                    var dy = image.Data[j+2*w*ch+c]-image.Data[j-2*w*ch+c];
                    var g = dx*dx+dy*dy;
                    if(g>strength){strength=g;gx=dx;gy=dy;}
                }
                if (strength<35*35) continue;
                var normal = (int)Math.Round(Math.Atan2(gy,gx)*180/Math.PI);
                for(int offset=-5;offset<=5;offset++)
                {
                    int a = (normal+offset+360)%180;
                    int r = (int)Math.Round((x*cos[a]+y*sin[a])/2)+bins/2;
                    if ((uint)r < (uint)bins) votes[a*bins+r]++;
                }
            }
        }
        var peaks = new List<Line>();
        for(int a=0;a<angles;a++)
        for(int r=0;r<bins;r++)
        {
            var count=votes[a*bins+r];
            if(count>=Math.Max(12,Math.Min(w,h)/15))
                peaks.Add(new(a,2*(r-bins/2),count));
        }
        var lines=new List<Line>();
        foreach(var line in peaks.OrderByDescending(p=>p.Votes))
        {
            if(lines.Any(p=>AngleDiff(p.Angle,line.Angle)<=4 && RhoDiff(p,line)<=8)) continue;
            lines.Add(line);
            if(lines.Count==48) break;
        }
        var pairs=new List<Pair>();
        for(int i=0;i<lines.Count;i++)
        for(int j=i+1;j<lines.Count;j++)
        {
            var a=lines[i];var b=lines[j];
            if(AngleDiff(a.Angle,b.Angle)>24) continue;
            if(RhoDiff(a,b)<Math.Min(w,h)*.08) continue;
            pairs.Add(new(a,b));
        }
        var candidates=new List<Candidate>();
        for(int i=0;i<pairs.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            for(int j=i+1;j<pairs.Count;j++)
            {
                var a=pairs[i];var b=pairs[j];
                if(AngleDiff(a.A.Angle,b.A.Angle)<55 || AngleDiff(a.B.Angle,b.B.Angle)<55) continue;
                var raw=new[] { Cross(a.A,b.A),Cross(a.A,b.B),Cross(a.B,b.B),Cross(a.B,b.A) };
                if(raw.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)||p.X<1||p.Y<1||p.X>w-2||p.Y>h-2)) continue;
                var cx=raw.Average(p=>p.X);var cy=raw.Average(p=>p.Y);
                var ordered=raw.OrderBy(p=>Math.Atan2(p.Y-cy,p.X-cx)).ToArray();
                var k=Enumerable.Range(0,4).MinBy(k=>ordered[k].X/w+ordered[k].Y/h);
                var p=Enumerable.Range(0,4).Select(n=>ordered[(k+n)%4]).ToArray();
                double area=0;
                for(int n=0;n<4;n++)area+=p[n].X*p[(n+1)%4].Y-p[n].Y*p[(n+1)%4].X;
                area=Math.Abs(area)/2/(w*h);
                if(area<.035||area>.91)continue;
                var quad=new DocumentQuad(Norm(p[0]),Norm(p[1]),Norm(p[2]),Norm(p[3]));
                if(!quad.IsValid)continue;
                double support=0;double min=1;bool complete=true;
                for(int n=0;n<4;n++)
                {
                    var edge=Support(p[n],p[(n+1)%4]);
                    min=Math.Min(min,edge.Fraction);support+=edge.Fraction;
                    // A large unrelated table edge must not close incomplete document sides.
                    if(min<.70 || edge.MiddleGap || !edge.EndsSupported){complete=false;break;}
                }
                if(!complete||support<3.2)continue;
                // Completeness matters more than the area of a rectangle assembled from unrelated lines.
                var score=(support/4)*Math.Sqrt(area)*min+.10*min;
                candidates.Add(new(quad,score,area));
            }
        }
        if(candidates.Count==0)return null;
        var best=candidates.MaxBy(c=>c.Score);
        // A second separate comparable rectangle is ambiguous, not a crop instruction.
        if(candidates.Any(c=>c.Score>best.Score*.91 && c.Area>best.Area*.45 &&
            !OverlapsCenter(c.Quad,best.Quad)&&!OverlapsCenter(best.Quad,c.Quad)))return null;
        return best.Quad;

        DocumentPoint Norm(P p)=>new(p.X/(w-1),p.Y/(h-1));
        P Cross(Line a,Line b)
        {
            var det=cos[a.Angle]*sin[b.Angle]-sin[a.Angle]*cos[b.Angle];
            if(Math.Abs(det)<.01)return new(double.NaN,double.NaN);
            return new((a.Rho*sin[b.Angle]-b.Rho*sin[a.Angle])/det,(cos[a.Angle]*b.Rho-cos[b.Angle]*a.Rho)/det);
        }
        EdgeSupport Support(P a,P b)
        {
            var dx=b.X-a.X;var dy=b.Y-a.Y;var len=Math.Sqrt(dx*dx+dy*dy);
            if(len<Math.Min(w,h)*.07)return default;
            var nx=-dy/len;var ny=dx/len;int count=0;
            const int samples=24;
            int gap=0;bool middleGap=false;
            int startSupport=0,endSupport=0;
            for(int i=0;i<samples;i++)
            {
                double t=(i+1.0)/(samples+1);
                var x=a.X+dx*t;var y=a.Y+dy*t;
                bool supported=false;
                // A real perimeter is a color transition between regions, not a narrow
                // streak. Require both the near gradient and a wider contrast across it.
                // Keep the wider samples inside the image for documents near its edge.
                for(int o=-3;o<=3 && !supported;o++)
                {
                    var near=Contrast(o,2);
                    var far=Math.Min(Contrast(0,6,true),Contrast(0,10,true));
                    if(near>=28 && far>=24) supported=true;
                }
                if(supported)
                {
                    count++;gap=0;
                    if(i<5)startSupport++;
                    if(i>=samples-5)endSupport++;
                }
                else if(i>=5 && i<=18){gap++;if(gap>=5)middleGap=true;}

                int Contrast(int offset,int distance,bool clamp=false)
                {
                    var ix=(int)Math.Round(x+nx*(offset+distance));
                    var iy=(int)Math.Round(y+ny*(offset+distance));
                    var ox=(int)Math.Round(x+nx*(offset-distance));
                    var oy=(int)Math.Round(y+ny*(offset-distance));
                    if(clamp){ix=Math.Clamp(ix,0,w-1);iy=Math.Clamp(iy,0,h-1);ox=Math.Clamp(ox,0,w-1);oy=Math.Clamp(oy,0,h-1);}
                    if(ix<0||iy<0||ox<0||oy<0||ix>=w||ox>=w||iy>=h||oy>=h)return 0;
                    int strongest=0;
                    for(int c=0;c<ch;c++)
                        strongest=Math.Max(strongest,Math.Abs(image.Data[(iy*w+ix)*ch+c]-image.Data[(oy*w+ox)*ch+c]));
                    return strongest;
                }
            }
            return new(count/(double)samples,middleGap,startSupport>=3 && endSupport>=3);
        }
    }

    private static int AngleDiff(int a,int b)=>Math.Min(Math.Abs(a-b),180-Math.Abs(a-b));
    private static double RhoDiff(Line a,Line b)=>Math.Abs(a.Rho-(Math.Abs(a.Angle-b.Angle)>90?-b.Rho:b.Rho));
    private static bool OverlapsCenter(DocumentQuad outer,DocumentQuad inner)
    {
        DocumentPoint[] a=[outer.TopLeft,outer.TopRight,outer.BottomRight,outer.BottomLeft];
        DocumentPoint[] b=[inner.TopLeft,inner.TopRight,inner.BottomRight,inner.BottomLeft];
        var x=b.Average(p=>p.X);var y=b.Average(p=>p.Y);
        for(int i=0;i<4;i++)
        {
            var p=a[i];var q=a[(i+1)%4];
            if((q.X-p.X)*(y-p.Y)-(q.Y-p.Y)*(x-p.X)<0)return false;
        }
        return true;
    }
}
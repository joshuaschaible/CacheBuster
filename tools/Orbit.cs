using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// Render a small original planetary panorama once at build time.
static class Orbit
{
    const int W=2000, H=444, N=1024;
    static readonly double[] field=new double[N*N];
    static double Sat(double t) { return Math.Max(0,Math.Min(1,t)); }
    static double Smooth(double t) { t=Sat(t); return t*t*(3-2*t); }
    static double Value(int x,int y) { return field[(x&1023)+((y&1023)<<10)]; }
    static double Noise(double x,double y)
    {
        int a=(int)Math.Floor(x), b=(int)Math.Floor(y);
        double u=Smooth(x-a), v=Smooth(y-b);
        return (1-v)*((1-u)*Value(a,b)+u*Value(a+1,b))+v*((1-u)*Value(a,b+1)+u*Value(a+1,b+1));
    }
    static double Fbm(double x,double y,int steps)
    {
        double sum=0, k=.54;
        while(steps-->0)
        {
            sum+=Noise(x,y)*k;
            double t=x*1.77-y*1.12;
            y=1.12*x+1.77*y+20;
            x=t+71; k*=.55;
        }
        return sum;
    }
    static byte Clamp(double x) { return (byte)Math.Max(0,Math.Min(255,x)); }
    static void Pixel(byte[] pixels,int i,int j)
    {
        double x=i*.5, y=j*.5, u=x-755, v=y-138, d=Math.Sqrt(u*u+v*v);
        double r=13,g=19,b=27;
        if (x>275)
        {
            double cloud=Fbm(x*.008,y*.015,7);
            double haze=Math.Pow(Sat((cloud-.26)*1.9),2)*Math.Exp(-Math.Abs(y+.27*u-114)/40);
            double star=Value(i,j)>.997 ? 185*Math.Pow(Value(i+4,j+3),2):0;
            r=6+star+21*haze; g=13+star+52*haze; b=24+star+74*haze;
            double arclight=Sat((-u*.62-v*.78)/Math.Max(d,1));
            double glow=Math.Exp(-Math.Abs(d-115)/26)*(.035+.965*arclight);
            r+=20*glow;g+=132*glow;b+=158*glow;
            if (d<115)
            {
                double a=u/115, c=v/115, z=Math.Sqrt(1-a*a-c*c);
                double light=Sat((-a*.60-c*.74-z*.52+.1)*1.14);
                double lat=(c*.91+a*.36+z*.13), lon=Math.Atan2(a*.91-c*.36,z);
                double t=Fbm(lon*3+12,lat*5,5);
                double mass=Fbm(lon*6+7*t,lat*13+3*t,8);
                double detail=Fbm(50*lon,lat*80+mass*11,4);
                double land=Smooth((mass-.42)*6);
                double tops=Smooth((Fbm(lon*8+t*6,lat*22-3*t,7)+detail*.16-.56)*7);
                double albedo=.20+land*.38+tops*.44+detail*.25;
                r=6+light*(albedo*70+tops*43);
                g=13+light*albedo*191;
                b=24+light*albedo*202;
                double atmosphere=Math.Pow(1-z,3)*(.08+arclight)*2;
                double rim=Math.Exp((d-115)*.91)*(.1+arclight)*1.6;
                r+=19*atmosphere+153*rim;
                g+=125*atmosphere+222*rim;
                b+=181*atmosphere+230*rim;
            }
            double q=u*.94-v*.341, w=v*.94+u*.341;
            double ring=Math.Sqrt(q*q+Math.Pow(w/.218,2));
            if ((d>115 || w>0) && ring>139 && ring<310)
            {
                double k=Smooth((ring-139)/37)*Smooth((310-ring)/52);
                double grain=Noise(ring*1.85,13);
                double bands=.17+.29*Noise(ring*.17,8)+grain*.37;
                if (ring>218 && ring<225) bands*=.14;
                if (ring>236) bands*=.52;
                if (ring>261) bands*=.34;
                double bright=k*(bands+Math.Exp(-Math.Abs(ring-215)*.8)*.6+Math.Exp(-Math.Abs(ring-241)*.9)*.32);
                bright*=.41+.67*Sat((180-q)/210);
                r+=116*bright;g+=184*bright;b+=187*bright;
            }
            double m=(x-538)/17,n=(y-73)/17,md=m*m+n*n;
            if (md<1)
            {
                double l=Sat(-m*.85-n*.45-.23*Math.Sqrt(1-md))*(.6+Noise(x*.5,y*.5)*.46);
                r=10+97*l;g=19+142*l;b=30+159*l;
            }
            double fade=Smooth((x-295)/230);
            r=13+(r-13)*fade; g=19+(g-19)*fade;b=27+(b-27)*fade;
        }
        int offset=(i+j*W)*4;
        pixels[offset]=Clamp(b);pixels[offset+1]=Clamp(g);pixels[offset+2]=Clamp(r);pixels[offset+3]=255;
    }
    public static void Main(string[] args)
    {
        var rand=new Random(7213);
        for(int i=0;i<field.Length;i++)field[i]=rand.NextDouble();
        var pixels=new byte[W*H*4];
        Parallel.For(0,H,j=>{ for(int i=0;i<W;i++)Pixel(pixels,i,j); });
        using(var bitmap=new Bitmap(W,H,PixelFormat.Format32bppArgb))
        {
            var data=bitmap.LockBits(new Rectangle(0,0,W,H),ImageLockMode.WriteOnly,bitmap.PixelFormat);
            Marshal.Copy(pixels,0,data.Scan0,pixels.Length);
            bitmap.UnlockBits(data);
            bitmap.Save(args[0],ImageFormat.Png);
        }
    }
}

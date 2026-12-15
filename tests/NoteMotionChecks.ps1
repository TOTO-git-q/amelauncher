# Purely numerical checks on the exact runtime source. No game or device.
$ErrorActionPreference='Stop'
$clock=Get-Content -LiteralPath "$PSScriptRoot\..\runtime\Patches\VisualStepClock.cs" -Raw -Encoding UTF8
$checks=@'
namespace AmeRuntime.Patches
{
    public static class MotionCheck
    {
        static void Require(bool value,string reason) {if (!value) throw new Exception(reason);}
        public static string Check()
        {
            var clock = new VisualStepClock();
            double maxError=0;
            int count=0;
            foreach(double hz in new double[]{60,59.94})
            {
                double raw=0,draw=0,mean=0;
                clock=new VisualStepClock();
                float last=0,prior=0;
                for(int i=0;i<24000;i++)
                {
                    float t=(float)(i*1000.0/hz+((i%2==0)?-1.6:1.6)+100.0);
                    float value=clock.Sample(t);
                    if(i==0)Require(value==t,"first tick moved");
                    Require(clock.Source==t,"source clock mutated");
                    Require(Math.Abs(t-value)<=3.001,"visual time unbounded");
                    Require(value>prior,"note moved backwards");
                    maxError=Math.Max(maxError,Math.Abs(t-value));
                    if(i>=60)
                    {
                        raw+=Math.Abs(t-last-1000/hz);
                        draw+=Math.Abs(value-prior-1000/hz);
                        mean+=value-t;
                    }
                    last=t;prior=value;count++;
                }
                Require(draw<raw*0.18,"failed to reduce alternating jitter");
                Require(Math.Abs(mean/23940)<0.2,"sustained timing drift");
                Require(clock.Sample(last)==last && !clock.Continuous,"pause");
                foreach(float jump in new float[]{33, 55, 3000, -1500, 8, 0, 23, -300})
                {
                    last+=jump;
                    Require(clock.Sample(last)==last && !clock.Continuous,"seek, stall or rate change");
                }
            }
            clock=new VisualStepClock();
            for (int i=0;i<12000;i++)
            {
                float t=(float)(i*1000.0/60);
                Require(Math.Abs(clock.Sample(t)-t)<0.05,"changed a well-paced frame");
                count++;
            }
            // Two alternating CPU samples can be more than 22.5 and
            // less than 11 ms apart while the display still ticks at 60 Hz.
            clock=new VisualStepClock();
            for(int i=0;i<90;++i) clock.Sample((float)((i+1)*1000.0/60));
            double cumulative=0;
            for(int i=0;i<4000;++i)
            {
                float prev=clock.Visual;
                float source=(float)((91+i)*1000.0/60+(i%2==0?3.05:-3.05));
                float value=clock.Sample(source);
                Require(clock.Continuous && clock.Source==source,"mistook scheduling jitter for a skipped refresh");
                Require(Math.Abs(value-source)<=3.001,"jitter correction limit");
                Require(Math.Abs(value-prev-VisualStepClock.Period)<0.5,"visible short/long alternation");
                cumulative+=value-source;
                count++;
            }
            Require(Math.Abs(cumulative/4000)<0.1,"asymmetric correction");
            float missed=clock.Source+33.33f;
            Require(clock.Sample(missed)==missed && !clock.Continuous,"missed refresh retained phase");
            // Timing sequence from a guest session. A slow draw must not
            // cause an immediate second correction in the opposite direction.
            float[] actual={164359.656f,164376.281f,164390.047f,164407.828f,164424.750f,
                164438.797f,164459.266f,164471.328f,164497.625f,164507.391f,164525.969f};
            clock=new VisualStepClock();
            for(int i=0;i<actual.Length;++i)
            {
                float before=clock.Visual;
                float visual=clock.Sample(actual[i]);
                if(i>=8) Require(Math.Abs(visual-before-VisualStepClock.Period)<4.8,"guest phase spike");
                Require(clock.Source==actual[i] && Math.Abs(visual-actual[i])<=3.001,"guest timing changed");
                count++;
            }
            return "PASS "+count+" motion samples, 60 / 59.94 Hz, bounds, drift, pause, seek and stalls";
        }
    }
}
'@
Add-Type -TypeDefinition ($clock+[Environment]::NewLine+$checks)
[AmeRuntime.Patches.MotionCheck]::Check()

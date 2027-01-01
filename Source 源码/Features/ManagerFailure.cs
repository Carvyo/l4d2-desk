using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // The last managed failure of the desktop process is independent of game
    // telemetry. Never write messages, arguments, source paths or stack traces.
    internal static class ManagerFailure
    {
        internal enum Stage { Startup, Window, Restart, Background }
        const string Marker="L4D2Desk.Error.1\r\n";
        internal const string Name="manager-error.txt";
        static bool Label(string name)=>name!=null&&Regex.IsMatch(name,@"\A[A-Za-z_][A-Za-z_0-9]{0,79}\z");

        static string Origin(Exception cause)
        {
            var trace=new StackTrace(cause,false);
            for(int i=0;i<trace.FrameCount&&i<64;i++)
            {
                var method=trace.GetFrame(i)?.GetMethod();
                var owner=method?.DeclaringType;
                if(owner==null||owner.Assembly!=typeof(Desktop).Assembly)continue;
                while(owner!=null&&!Label(owner.Name))owner=owner.DeclaringType;
                if(owner!=null)return owner.Name+(Label(method.Name)?"."+method.Name:"");
            }
            return "unknown";
        }

        internal static bool Record(Exception error,Stage stage)
        {
            try
            {
                if(error==null||!Enum.IsDefined(typeof(Stage),stage))return false;
                Exception cause=error.GetBaseException();
                var t=cause.GetType();
                string name=(t.Assembly==typeof(Exception).Assembly||t.Assembly==typeof(Desktop).Assembly)&&Label(t.Name)?t.Name:"Exception";
                var text=Marker+DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'",CultureInfo.InvariantCulture)+
                    "\r\nL4D2 Desk "+typeof(Desktop).Assembly.GetName().Version.ToString(3)+
                    "\r\nStage = "+stage+"\r\nException = "+name+"\r\nHRESULT = "+ExitEvidence.Hex(unchecked((uint)cause.HResult))+
                    "\r\nOrigin = "+Origin(cause)+"\r\n";
                var home=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                Dir(home);
                var folder=Path.Combine(home,"L4D2Desk-Data");
                if(!Exists(folder))Directory.CreateDirectory(folder);
                Dir(folder);
                var path=Path.Combine(folder,Name);
                var expected="-";
                if(Exists(path))
                {
                    byte[] prior=Read(path,1024);
                    string body=Encoding.ASCII.GetString(prior);
                    if(!body.StartsWith(Marker,StringComparison.Ordinal)||body.Length<Marker.Length+64)return false;
                    var before=body.Substring(0,body.Length-64);
                    if(body!=before+Hash(Encoding.ASCII.GetBytes(before)))return false;
                    expected=Hash(prior);
                }
                var bytes=Encoding.ASCII.GetBytes(text+Hash(Encoding.ASCII.GetBytes(text)));
                Preferences.WritePreference(path,expected,bytes);
                return Hash(path)==Hash(bytes);
            }
            catch(Exception){return false;} // Do not mask the original failure.
        }
    }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // This optional backend is never installed or fetched by the application.
    // Pin the complete upstream release before opening a single tar member.
    // Source for digest and length: github.com/doitsujin/dxvk/releases/tag/v3.2.1
    internal static class VulkanPackage
    {
        internal const string Name="dxvk-3.2.1.tar.gz";
        internal const string Runtime="DeskVk64.dll";
        internal const string Release="https://github.com/doitsujin/dxvk/releases/tag/v3.2.1";
        internal const string Fingerprint="18798917339C189A6B310F7F72A52FB85BBFFC3B2C947B7934B5D271E522405C";
        const int ArchiveLength=18671440;
        const string Member="dxvk-3.2.1/x64/d3d9.dll";
        // One local archive can be shared by adjacent portable releases.
        // Selecting Vulkan is always explicit and Load still verifies every byte.
        internal static string Default
        {
            get
            {
                var home=AppDomain.CurrentDomain.BaseDirectory;
                string local=Path.Combine(home,Name);
                if(File.Exists(local))return local;
                var parent=new DirectoryInfo(home).Parent;
                if(parent==null)return local;
                string shared=Path.Combine(parent.FullName,"Vulkan 可选组件",Name);
                return File.Exists(shared)&&Library.Plain(shared)?shared:local;
            }
        }
        internal static byte[] Load(string archive)
        {
            Assert(!string.IsNullOrWhiteSpace(archive),Ui.T("请从 DXVK 官方发布页选择 ")+Name+Ui.T("。"));
            var gz=Read(archive,ArchiveLength);
            Assert(gz.Length==ArchiveLength && Hash(gz)==Fingerprint,
                Ui.T("DXVK 压缩包校验未通过。请选择官方原始 ")+Name+Ui.T("，不要解压或重新打包。"));
            return Extract(gz);
        }
        static void ReadExact(Stream stream,byte[] data,int length)
        {
            int at=0;
            while(at<length){
                int n=stream.Read(data,at,length-at);
                Assert(n>0,Ui.T("DXVK 压缩包不完整。"));at+=n;
            }
        }
        static long Size(byte[] header)
        {
            long size=0;
            for(int i=124;i<136;++i){
                byte c=header[i];
                if(c==0||c==32)continue;
                Assert(c>=48&&c<=55,Ui.T("DXVK 归档大小字段有误。"));
                size=size*8+c-48;
            }
            return size;
        }
        // Never use archive names as paths. Only return bytes of the x64 D3D9 provider.
        static byte[] Extract(byte[] compressed)
        {
            string problem=Ui.T("DXVK 包中未找到可用的 64 位 Direct3D 9 组件。");
            using(var input=new MemoryStream(compressed,false))
            using(var stream=new GZipStream(input,CompressionMode.Decompress))
            {
                byte[] block=new byte[512],skip=new byte[32768];
                long remaining=192L<<20;
                for(int i=0;i<256;i++){
                    ReadExact(stream,block,block.Length);
                    if(block[0]==0)break;
                    string path=Encoding.ASCII.GetString(block,0,100).TrimEnd('\0');
                    long size=Size(block),padded=(size+511)&~511L;
                    remaining-=512+padded;Assert(remaining>=0,problem);
                    if(path==Member||path=="./"+Member){
                        Assert((block[156]==0||block[156]==48)&&size>=1024&&size<=48L*1024*1024,problem);
                        var data=new byte[(int)size];ReadExact(stream,data,data.Length);
                        int pe=BitConverter.ToInt32(data,60);
                        Assert(data[0]=='M'&&data[1]=='Z'&&pe>=64&&pe<=data.Length-26&&
                            BitConverter.ToUInt32(data,pe)==0x00004550&&BitConverter.ToUInt16(data,pe+4)==0x8664&&
                            (BitConverter.ToUInt16(data,pe+22)&0x2000)!=0 && BitConverter.ToUInt16(data,pe+24)==0x20b,problem);
                        return data;
                    }
                    while(padded>0){
                        int n=(int)Math.Min(padded,skip.Length);
                        ReadExact(stream,skip,n);padded-=n;
                    }
                }
            }
            throw new InvalidDataException(problem);
        }
#if VERIFICATION
        internal static byte[] TestExtract(byte[] data)=>Extract(data);
#endif
    }
}

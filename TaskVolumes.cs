using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Globalization;

public static class TaskVolumes
{
    static readonly StringComparer Ordinal = StringComparer.Ordinal;
    static string Digest(Stream src, Stream dest = null)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072];
        int n;
        while ((n=src.Read(buffer,0,buffer.Length)) > 0) {
            sha.AppendData(buffer,0,n);
            if (dest != null) dest.Write(buffer,0,n);
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }
    static IEnumerable<string[]> Rows(ZipArchive z,string entry,int columns)
    {
        using var input = z.GetEntry(entry).Open();
        using var text = new StreamReader(input,Encoding.UTF8);
        text.ReadLine();
        string line;
        while ((line=text.ReadLine())!=null) {
            var c=line.Split('\t');
            if(c.Length!=columns) throw new InvalidDataException("Invalid "+entry);
            yield return c;
        }
    }
    static void CheckPath(string path)
    {
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
            if(!d.Exists || (d.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                throw new IOException("Missing, linked or offline folder");
    }
    static string SafeChild(string root,string rel)
    {
        if(String.IsNullOrWhiteSpace(rel) || rel.Contains(':') || Path.IsPathRooted(rel) ||
           rel.Split('\\','/').Any(x=>x=="" || x=="." || x==".." || x.EndsWith(' ') || x.EndsWith('.')))
            throw new IOException("Unsafe name");
        var path=Path.GetFullPath(Path.Combine(root,rel));
        if(!path.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Outside root");
        return path;
    }
    static Dictionary<string,string[]> Objects(ZipArchive z,string vol)
    {
        if(vol.Length!=4||!vol.All(Char.IsAsciiDigit)) throw new InvalidDataException("Bad volume ID");
        var items=Rows(z,"objects.tsv",6).Where(x=>x[0]==vol).ToDictionary(x=>x[1],Ordinal);
        if(items.Count==0 || items.Keys.Any(h=>h.Length!=64 || !h.All(Uri.IsHexDigit)))
            throw new InvalidDataException("Invalid volume index");
        return items;
    }
    public static string Pack(string catalog,string volume,string age,string recipient,string output)
    {
        if(File.Exists(output))throw new IOException("Archive exists");
        CheckPath(Path.GetDirectoryName(Path.GetFullPath(output)));
        using var z=ZipFile.OpenRead(catalog);
        var roots=Rows(z,"roots.tsv",2).ToDictionary(x=>x[0],x=>x[1],Ordinal);
        var entries=Objects(z,volume);
        var p=new ProcessStartInfo(age){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
        foreach(string arg in new[]{"-e","-R",recipient})p.ArgumentList.Add(arg);
        using var encrypted=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var proc=Process.Start(p);
        var copy=proc.StandardOutput.BaseStream.CopyToAsync(encrypted);
        long count=0,total=0;
        try {
            using var input=proc.StandardInput.BaseStream;
            using var pack=new ZipArchive(input,ZipArchiveMode.Create,true);
            foreach(var pair in entries){
                var f=pair.Value;
                var path=SafeChild(roots[f[4]],f[5]);
                CheckPath(Path.GetDirectoryName(path));
                var attr=File.GetAttributes(path);
                if((attr & (FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.Encrypted))!=0)
                    throw new IOException("Unavailable source");
                using var src=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(src.Length!=long.Parse(f[2],CultureInfo.InvariantCulture))throw new IOException("Length changed");
                var entry=pack.CreateEntry(pair.Key,CompressionLevel.Fastest);
                entry.LastWriteTime=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);
                using var target=entry.Open();
                if(Digest(src,target)!=pair.Key)throw new IOException("Content changed");
                count++;total+=src.Length;
            }
        } finally {
            proc.StandardInput.BaseStream.Close();
            copy.GetAwaiter().GetResult();
            proc.WaitForExit();
        }
        if(proc.ExitCode!=0)throw new IOException("age encryption failed");
        encrypted.Flush(true);
        return $"Packed {count} unique files, {total} source bytes, {encrypted.Length} encrypted bytes";
    }
    public static string Check(string catalog,string volume,string decrypted,string restore)
    {
        using var z=ZipFile.OpenRead(catalog);
        var expected=Objects(z,volume);
        using var files=ZipFile.OpenRead(decrypted);
        var members=files.Entries.ToDictionary(x=>x.FullName,Ordinal);
        if(members.Count!=expected.Count)throw new InvalidDataException("Entry count mismatch");
        long total=0;
        foreach(var e in members){
            var meta=expected[e.Key];
            if(e.Value.Length!=long.Parse(meta[2],CultureInfo.InvariantCulture))throw new InvalidDataException("Length mismatch");
            using var data=e.Value.Open();
            if(Digest(data)!=e.Key)throw new InvalidDataException("SHA-256 mismatch");
            total+=e.Value.Length;
        }
        var paths=Rows(z,"files.tsv",7).Where(row=>row[6]==volume).ToList();
        var counts=paths.GroupBy(row=>row[2]).ToDictionary(g=>g.Key,g=>g.Count(),Ordinal);
        if(counts.Count!=expected.Count||expected.Any(x=>counts[x.Key]!=int.Parse(x.Value[3],CultureInfo.InvariantCulture)))
            throw new InvalidDataException("Copy count mismatch");
        if(!string.IsNullOrEmpty(restore)){
            var dest=Path.GetFullPath(restore);
            if(File.Exists(dest)||Directory.Exists(dest))throw new IOException("Use a new output folder");
            CheckPath(Path.GetDirectoryName(dest));
            Directory.CreateDirectory(dest);
            foreach(var f in paths){
                if(f[0].Length!=4||f[0][0]!='T'||!f[0].Substring(1).All(Char.IsAsciiDigit))
                    throw new InvalidDataException("Bad folder code");
                string file=SafeChild(dest,Path.Combine(f[0],f[1].Replace('\\',Path.DirectorySeparatorChar)));
                string dir=Path.GetDirectoryName(file);
                Directory.CreateDirectory(dir);
                CheckPath(dir);
                using(var src=members[f[2]].Open())
                using(var dst=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    if(Digest(src,dst)!=f[2] || dst.Length!=long.Parse(f[3],CultureInfo.InvariantCulture))
                        throw new InvalidDataException("Restore mismatch");
                }
                File.SetLastWriteTimeUtc(file,new DateTime(long.Parse(f[4],CultureInfo.InvariantCulture),DateTimeKind.Utc));
                using(var restored=File.OpenRead(file))
                    if(Digest(restored)!=f[2]) throw new IOException("Read-back mismatch");
            }
        }
        return $"Verified {members.Count} SHA-256 digests, {total} source bytes, {paths.Count} paths. Restored: {!string.IsNullOrEmpty(restore)}";
    }
}

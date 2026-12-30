using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Aragonite {
    internal sealed class MinecraftSession {
        internal string Id, Name, AccessToken;
    }

    // Offline-only profile. No Microsoft, Xbox or Minecraft service login is used.
    internal static class OfflineProfile {
        internal static MinecraftSession Create(string name) {
            if(!Regex.IsMatch(name??"","^[A-Za-z0-9_]{1,16}$"))throw new IOException("Le pseudo hors-ligne doit contenir 1 à 16 caractères : lettres, chiffres ou tiret bas.");
            // Same deterministic offline UUID as Java's UUID.nameUUIDFromBytes("OfflinePlayer:" + name).
            byte[] hash;
            using(var md5=MD5.Create())hash=md5.ComputeHash(Encoding.UTF8.GetBytes("OfflinePlayer:"+name));
            hash[6]=(byte)((hash[6]&0x0F)|0x30);
            hash[8]=(byte)((hash[8]&0x3F)|0x80);
            string id=BitConverter.ToString(hash).Replace("-","").ToLowerInvariant();
            return new MinecraftSession { Id=id, Name=name, AccessToken="0" };
        }
        internal static void RunTests() {
            var profile=Create("Steve");
            if(profile.Id!="5627dd98e6be3c21b8a8e92344183641"||profile.Name!="Steve"||profile.AccessToken!="0")
                throw new Exception("Test de session hors-ligne échoué.");
            bool rejectedName=false;try{Create("nom invalide!");}catch(IOException){rejectedName=true;}
            if(!rejectedName)throw new Exception("Pseudo hors-ligne invalide accepté.");
        }
    }
}

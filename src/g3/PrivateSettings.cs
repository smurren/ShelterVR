using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ShelterVR.G1B
{
    // The normal development launch has a private persistent game save
    // and preference overrides. Seed values from the original read path.
    public static class PrivateSettings
    {
        private static readonly string directory=Environment.GetEnvironmentVariable("SHELTERVR_G4_SAVE");
        private static readonly Dictionary<string,string> values=new Dictionary<string,string>();
        private static bool initialized,dirty;
        private static string FileName {get{return Path.Combine(directory,"settings.txt");}}
        private static bool Private {get{return !String.IsNullOrEmpty(directory);}}
        private static void Load()
        {
            if(initialized)return;
            initialized=true;
            if(!File.Exists(FileName))return;
            foreach(string line in File.ReadAllLines(FileName)){
                int delimiter=line.IndexOf('\t');
                if(delimiter>0)values[line.Substring(0,delimiter)]=line.Substring(delimiter+1);
            }
        }
        public static bool HasKey(string key)
        {
            if(Private){Load();if(values.ContainsKey(key))return true;}
            return PlayerPrefs.HasKey(key);
        }
        public static int GetInt(string key){return GetInt(key,0);}
        public static int GetInt(string key,int fallback)
        {
            if(Private){
                Load();string value;int result;
                if(values.TryGetValue(key,out value)&&Int32.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out result))return result;
            }
            return PlayerPrefs.GetInt(key,fallback);
        }
        public static float GetFloat(string key,float fallback)
        {
            if(Private){
                Load();string value;float result;
                if(values.TryGetValue(key,out value)&&Single.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out result))return result;
            }
            return PlayerPrefs.GetFloat(key,fallback);
        }
        public static void SetInt(string key,int value)
        {
            if(!Private){PlayerPrefs.SetInt(key,value);return;}
            Load();values[key]=value.ToString(CultureInfo.InvariantCulture);dirty=true;
        }
        public static void SetFloat(string key,float value)
        {
            if(!Private){PlayerPrefs.SetFloat(key,value);return;}
            Load();values[key]=value.ToString("R",CultureInfo.InvariantCulture);dirty=true;
        }
        public static void Save()
        {
            if(!Private){PlayerPrefs.Save();return;}
            if(!dirty)return;
            string temp=FileName+".tmp";
            using(StreamWriter output=new StreamWriter(temp)){
                foreach(KeyValuePair<string,string> item in values)output.WriteLine(item.Key+"\t"+item.Value);
            }
            if(File.Exists(FileName))File.Replace(temp,FileName,null);
            else File.Move(temp,FileName);
            dirty=false;
        }
    }
}

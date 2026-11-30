using System;
using System.Collections.Generic;
namespace BimTd.Core
{
    public sealed class DocumentKeyStore<T> where T : class
    {
        readonly object gate = new object();
        readonly Dictionary<T,string> keys = new Dictionary<T,string>();
        public string Get(T document)
        {
            if(document==null)throw new ArgumentNullException("document");
            lock(gate){string key;if(!keys.TryGetValue(document,out key)){key="doc:"+Guid.NewGuid().ToString("N");keys.Add(document,key);}return key;}
        }
        public void Forget(T document){if(document!=null)lock(gate)keys.Remove(document);}
        public void Clear(){lock(gate)keys.Clear();}
    }
}

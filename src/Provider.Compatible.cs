using System;
using System.Collections.Generic;
using System.Threading.Tasks;
[assembly:EeveeIme.RegisterModel(typeof(EeveeIme.CompatibleProvider))]
namespace EeveeIme {
  internal sealed class CompatibleProvider:ModelProvider {
    internal CompatibleProvider():base(2,"兼容 API","http://127.0.0.1:11434/v1",""){}
    public override ModelFeatures Features(ModelProfile p)=>base.Features(p)|ModelFeatures.CustomUrl;
  }
}

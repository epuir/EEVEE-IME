using System;
using System.Collections.Generic;
using System.Threading.Tasks;
[assembly:EeveeIme.RegisterModel(typeof(EeveeIme.OpenAIProvider))]
namespace EeveeIme {
  internal sealed class OpenAIProvider:ModelProvider {
    internal OpenAIProvider():base(0,"OpenAI","https://api.openai.com/v1","gpt-4.1-mini"){}
    internal override void Parameters(Dictionary<string,object> body,int tokens,Thinking effort){
      body["max_completion_tokens"]=Math.Max(tokens,1024);
    }
  }
}

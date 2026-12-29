using System;
namespace EeveeIme {
  internal sealed class ModelImageRejected:InvalidOperationException {
    internal ModelImageRejected(string message):base(message){}
  }
}

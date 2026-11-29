- **The worker's processing stages become the library `Kalla.Worker.Processing`** (#511, step 2): parse with the parser
  client, clean, detect, HTML extraction, chunking with the BGE-M3 token counter, personal data, embedding and their
  stores move out of `Kalla.Worker` into a class library that references only `Kalla.Worker.Core` among the worker's
  projects, never the connectors. Same process, image and `Kalla.Worker.dll`; nothing to do for operators.

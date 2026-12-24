- **A source with uploaded files can be edited** (#1713): *Edit* beside *Upload files* on the source's page changes its
  name, its information class and, in a public knowledge base, what happens to a file that may contain personal data.
  Until now only websites and address lists had *Edit*, so an administrator who raised the class of a knowledge base
  could not raise that of its files in the admin UI. Before it is saved, the page says that every file is processed
  again and which assistants use it, and afterwards how many documents are left with the old class.
- **The count of documents with the old information class goes away by itself** (#1713) also when a source's documents
  were done so quickly that its page never saw the run going. Until now the line stayed until the page was loaded again.

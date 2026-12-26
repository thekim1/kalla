- **What an interrupted processing left in the store is removed** (#1735): a page or a file is stored step by step while
  it is processed, and what was stored stayed for good when the processing was overtaken or given up and the content
  then changed or was deleted. The nightly maintenance looks for such files now, each information class once a week, and
  removes them after the blob purge delay (35 days), those from before the update too.

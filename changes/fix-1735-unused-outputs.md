- **What an interrupted processing left in the store is removed** (#1735): a page or a file is stored step by step while
  it is processed. When the processing was overtaken or given up and the content then changed or was deleted, what the
  steps had stored could stay for good. The nightly maintenance finds such files within a week now, those from before
  the update too, and they are removed after the blob purge delay (35 days).

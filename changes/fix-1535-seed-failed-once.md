- **A failed crawl seed counts once** (#1535): when another job ended a seed's claim first (the releaser giving up on
  the URL, for example), the fetch's commit no longer counts the seed as failed a second time. A run with a failing
  seed is no longer judged incomplete early because one seed counted twice.

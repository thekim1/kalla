- **A failed crawl seed counts once** (#1535): when another job ended a seed's claim first (the releaser giving up on
  the URL, for example), the fetch's commit no longer counts the seed as failed a second time. One seed counted twice
  could mark a run incomplete, or fail it as unreachable when the count reached the number of seeds.

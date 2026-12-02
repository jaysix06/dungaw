window.DUNGAW_BENCH = {
    "date":  "2026-12-02",
    "machine":  {
                    "cpu":  "11th Gen Intel(R) Core(TM) i5-11400H @ 2.70GHz",
                    "threads":  12,
                    "ramGB":  16,
                    "windows":  "Microsoft Windows 11 Pro 26100"
                },
    "method":  {
                   "runs":  3,
                   "openGapSec":  4,
                   "settleSec":  30,
                   "sampleSec":  60,
                   "memory":  "Working set (private), summed over the browser\u0027s process tree, averaged every 5 s",
                   "idleCpu":  "Share of the whole CPU used by the same process tree over the sample, with no input",
                   "installed":  "Installed program on disk; for Chromium browsers the current version only",
                   "blank":  "The same, just opened with the browser\u0027s own new tab and nothing else",
                   "profiles":  "Fresh profile, default settings, after one warm-up launch"
               },
    "sites":  [
                  "https://www.youtube.com/",
                  "https://github.com/",
                  "https://www.reddit.com/",
                  "https://www.nytimes.com/",
                  "https://www.amazon.com/",
                  "https://www.theverge.com/",
                  "https://developer.mozilla.org/en-US/docs/Web/JavaScript",
                  "https://stackoverflow.com/questions",
                  "https://news.ycombinator.com/",
                  "https://en.wikipedia.org/wiki/Window"
              ],
    "browsers":  [
                     {
                         "name":  "Dungaw",
                         "version":  "1.1.3",
                         "installedMB":  182,
                         "memoryMB":  1242,
                         "idleCpu":  1.27,
                         "blankMemoryMB":  148,
                         "blankIdleCpu":  0.02,
                         "runs":  [
                                      {
                                          "memoryMB":  1231,
                                          "idleCpu":  1.33,
                                          "processes":  20,
                                          "blankMemoryMB":  148,
                                          "blankIdleCpu":  0.02
                                      },
                                      {
                                          "memoryMB":  1264,
                                          "idleCpu":  1.27,
                                          "processes":  21,
                                          "blankMemoryMB":  149,
                                          "blankIdleCpu":  0
                                      },
                                      {
                                          "memoryMB":  1242,
                                          "idleCpu":  1.2,
                                          "processes":  21,
                                          "blankMemoryMB":  147,
                                          "blankIdleCpu":  0.02
                                      }
                                  ],
                         "downloadMB":  87,
                         "updateMB":  0.2
                     },
                     {
                         "name":  "Chrome",
                         "version":  "158.0.8127.91",
                         "installedMB":  525,
                         "memoryMB":  1693,
                         "idleCpu":  1.57,
                         "blankMemoryMB":  202,
                         "blankIdleCpu":  0.07,
                         "runs":  [
                                      {
                                          "memoryMB":  1778,
                                          "idleCpu":  1.63,
                                          "processes":  47,
                                          "blankMemoryMB":  181,
                                          "blankIdleCpu":  0.07
                                      },
                                      {
                                          "memoryMB":  1693,
                                          "idleCpu":  1.57,
                                          "processes":  37,
                                          "blankMemoryMB":  202,
                                          "blankIdleCpu":  0.08
                                      },
                                      {
                                          "memoryMB":  1661,
                                          "idleCpu":  1.49,
                                          "processes":  37,
                                          "blankMemoryMB":  203,
                                          "blankIdleCpu":  0.05
                                      }
                                  ]
                     },
                     {
                         "name":  "Brave",
                         "version":  "158.1.100.59",
                         "installedMB":  1100,
                         "memoryMB":  1294,
                         "idleCpu":  1.58,
                         "blankMemoryMB":  180,
                         "blankIdleCpu":  0.05,
                         "runs":  [
                                      {
                                          "memoryMB":  1253,
                                          "idleCpu":  1.62,
                                          "processes":  20,
                                          "blankMemoryMB":  180,
                                          "blankIdleCpu":  0.05
                                      },
                                      {
                                          "memoryMB":  1304,
                                          "idleCpu":  1.56,
                                          "processes":  20,
                                          "blankMemoryMB":  182,
                                          "blankIdleCpu":  0.06
                                      },
                                      {
                                          "memoryMB":  1294,
                                          "idleCpu":  1.58,
                                          "processes":  20,
                                          "blankMemoryMB":  170,
                                          "blankIdleCpu":  0.05
                                      }
                                  ]
                     },
                     {
                         "name":  "Helium",
                         "version":  "158.0.8127.88",
                         "installedMB":  432,
                         "memoryMB":  1297,
                         "idleCpu":  1.43,
                         "blankMemoryMB":  187,
                         "blankIdleCpu":  0.06,
                         "runs":  [
                                      {
                                          "memoryMB":  1251,
                                          "idleCpu":  1.39,
                                          "processes":  22,
                                          "blankMemoryMB":  187,
                                          "blankIdleCpu":  0.06
                                      },
                                      {
                                          "memoryMB":  1347,
                                          "idleCpu":  1.43,
                                          "processes":  22,
                                          "blankMemoryMB":  188,
                                          "blankIdleCpu":  0.05
                                      },
                                      {
                                          "memoryMB":  1297,
                                          "idleCpu":  1.77,
                                          "processes":  22,
                                          "blankMemoryMB":  187,
                                          "blankIdleCpu":  0.07
                                      }
                                  ]
                     }
                 ],
    "missing":  [
                    "Edge"
                ]
};

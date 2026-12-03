- **The image scan's nine exceptions for 0.12.0's parser are gone** (#1258, #818): the released 0.13.0 parser image
  carries opencv-python-headless 5.1.0.95 (FFmpeg 9.0.2), which has none of them, and audit.yml now scans that image.
  The thirteen findings fixed only in FFmpeg 9.1 stay excepted until 2027-01-31.

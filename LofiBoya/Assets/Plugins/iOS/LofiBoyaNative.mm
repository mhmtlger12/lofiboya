#import <UIKit/UIKit.h>

extern "C" {

void LofiBoya_SaveImageToPhotos(const char* path) {
    if (path == nullptr) return;
    NSString* nsPath = [NSString stringWithUTF8String:path];
    if (nsPath == nil) return;
    UIImage* img = [UIImage imageWithContentsOfFile:nsPath];
    if (img == nil) return;
    dispatch_async(dispatch_get_main_queue(), ^{
        UIImageWriteToSavedPhotosAlbum(img, nil, nil, nil);
    });
}

void LofiBoya_Haptic(int style) {
    dispatch_async(dispatch_get_main_queue(), ^{
        UIImpactFeedbackStyle s = (style <= 0) ? UIImpactFeedbackStyleLight : UIImpactFeedbackStyleMedium;
        UIImpactFeedbackGenerator* gen = [[UIImpactFeedbackGenerator alloc] initWithStyle:s];
        [gen prepare];
        [gen impactOccurred];
    });
}

int LofiBoya_IsReduceMotionEnabled() {
    return UIAccessibilityIsReduceMotionEnabled() ? 1 : 0;
}

}

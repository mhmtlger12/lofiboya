#import <UIKit/UIKit.h>
#import <Photos/Photos.h>

static PHAuthorizationStatus LofiBoya_AddOnlyStatus() {
    if (@available(iOS 14, *)) return [PHPhotoLibrary authorizationStatusForAccessLevel:PHAccessLevelAddOnly];
    return [PHPhotoLibrary authorizationStatus];
}

static void LofiBoya_WriteImage(NSString* path) {
    UIImage* img = [UIImage imageWithContentsOfFile:path];
    if (img == nil) return;
    dispatch_async(dispatch_get_main_queue(), ^{
        UIImageWriteToSavedPhotosAlbum(img, nil, nil, nil);
    });
}

extern "C" {

/// Fotoğraflar'a ekleme izni: 0 = henüz sorulmadı, 1 = kısıtlı, 2 = reddedildi, 3 = izinli, 4 = sınırlı (izinli sayılır).
int LofiBoya_PhotoAuthStatus() {
    return (int)LofiBoya_AddOnlyStatus();
}

/// İzin varsa hemen kaydeder; henüz sorulmadıysa sistem izin penceresini açar ve yalnızca izin verilirse kaydeder.
/// Dönüş: 1 = kaydedildi ya da izin sorulup kaydedilecek, 0 = izin yok / dosya okunamadı.
int LofiBoya_SaveImageToPhotos(const char* path) {
    if (path == nullptr) return 0;
    NSString* nsPath = [NSString stringWithUTF8String:path];
    if (nsPath == nil || ![[NSFileManager defaultManager] fileExistsAtPath:nsPath]) return 0;

    PHAuthorizationStatus st = LofiBoya_AddOnlyStatus();
    if (st == PHAuthorizationStatusAuthorized || (int)st == 4) { LofiBoya_WriteImage(nsPath); return 1; }
    if (st != PHAuthorizationStatusNotDetermined) return 0;

    void (^handler)(PHAuthorizationStatus) = ^(PHAuthorizationStatus s) {
        if (s == PHAuthorizationStatusAuthorized || (int)s == 4) LofiBoya_WriteImage(nsPath);
    };
    if (@available(iOS 14, *)) [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:handler];
    else [PHPhotoLibrary requestAuthorization:handler];
    return 1;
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

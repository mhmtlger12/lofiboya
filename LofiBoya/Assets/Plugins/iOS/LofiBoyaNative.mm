#import <UIKit/UIKit.h>
#import <Photos/Photos.h>

static PHAuthorizationStatus LofiBoya_AddOnlyStatus() {
    if (@available(iOS 14, *)) return [PHPhotoLibrary authorizationStatusForAccessLevel:PHAccessLevelAddOnly];
    return [PHPhotoLibrary authorizationStatus];
}

static BOOL LofiBoya_IsAllowed(PHAuthorizationStatus s) {
    return s == PHAuthorizationStatusAuthorized || (int)s == 4;   // 4 = sınırlı erişim (iOS 14+), eklemeye yeter
}

/// Sonuç kodları (C# PhotoSaver ile aynı): 1 = Fotoğraflar'a kaydedildi, 0 = izin yok / reddedildi, -1 = yazılamadı.
typedef void (*LofiBoyaPhotoCallback)(int requestId, int result);

/// Geçici dosyayı siler ve sonucu ana kuyrukta C#'a bildirir (C# tarafı yine Unity ana iş parçacığına taşır).
static void LofiBoya_Finish(NSString* path, int requestId, LofiBoyaPhotoCallback cb, int result) {
    if (path != nil) [[NSFileManager defaultManager] removeItemAtPath:path error:nil];
    if (cb == NULL) return;
    dispatch_async(dispatch_get_main_queue(), ^{ cb(requestId, result); });
}

/// Fotoğraflar'a yazar; yazım GERÇEKTEN bitince (başarılı ya da değil) sonucu bildirir.
static void LofiBoya_WriteImage(NSString* path, int requestId, LofiBoyaPhotoCallback cb) {
    NSURL* url = [NSURL fileURLWithPath:path];
    [[PHPhotoLibrary sharedPhotoLibrary] performChanges:^{
        [PHAssetChangeRequest creationRequestForAssetFromImageAtFileURL:url];
    } completionHandler:^(BOOL success, NSError* error) {
        if (!success) NSLog(@"LofiBoya: Fotoğraflar'a yazılamadı: %@", error);
        LofiBoya_Finish(path, requestId, cb, success ? 1 : -1);
    }];
}

extern "C" {

/// Fotoğraflar'a ekleme izni: 0 = henüz sorulmadı, 1 = kısıtlı, 2 = reddedildi, 3 = izinli, 4 = sınırlı (izinli sayılır).
int LofiBoya_PhotoAuthStatus() {
    return (int)LofiBoya_AddOnlyStatus();
}

/// İzin varsa hemen yazar; henüz sorulmadıysa sistem izin penceresini açar ve kullanıcının CEVABINI bekler.
/// Sonuç her durumda tam bir kez cb ile gelir; geçici dosya her durumda silinir.
void LofiBoya_SaveImageToPhotosAsync(const char* path, int requestId, LofiBoyaPhotoCallback cb) {
    NSString* nsPath = path != nullptr ? [NSString stringWithUTF8String:path] : nil;
    if (nsPath == nil || ![[NSFileManager defaultManager] fileExistsAtPath:nsPath]) {
        LofiBoya_Finish(nsPath, requestId, cb, -1);
        return;
    }

    PHAuthorizationStatus st = LofiBoya_AddOnlyStatus();
    if (LofiBoya_IsAllowed(st)) { LofiBoya_WriteImage(nsPath, requestId, cb); return; }
    if (st != PHAuthorizationStatusNotDetermined) { LofiBoya_Finish(nsPath, requestId, cb, 0); return; }

    void (^handler)(PHAuthorizationStatus) = ^(PHAuthorizationStatus s) {
        if (LofiBoya_IsAllowed(s)) LofiBoya_WriteImage(nsPath, requestId, cb);
        else LofiBoya_Finish(nsPath, requestId, cb, 0);
    };
    if (@available(iOS 14, *)) [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:handler];
    else [PHPhotoLibrary requestAuthorization:handler];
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

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

#include <errno.h>
#include <fcntl.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

#if !__has_feature(objc_arc)
#error OriginalDocumentPicker.mm requires -fobjc-arc.
#endif

@class PAL3OriginalDocumentRequest;

static const int PAL3DocumentKindSave = 0;
static const int PAL3DocumentKindUnlocks = 1;
static const int PAL3DocumentKindCompletion = 2;
static const int PAL3DocumentKindGameDataFolder = 4;
static const int PAL3DocumentKindPlugin = 5;

static const uint64_t PAL3GameDataMaxFileBytes = 2ULL * 1024 * 1024 * 1024;
static const uint64_t PAL3GameDataMaxTotalBytes = 8ULL * 1024 * 1024 * 1024;
static const NSUInteger PAL3GameDataMaxFiles = 16384;
static const NSUInteger PAL3GameDataMaxDepth = 64;

static void PAL3DismissOwnedPicker(PAL3OriginalDocumentRequest *request);
static void PAL3PickerDidDisappear(PAL3OriginalDocumentRequest *request);
static void PAL3StageSelection(PAL3OriginalDocumentRequest *request, NSArray<NSURL *> *urls);

@interface PAL3OriginalDocumentPicker : UIDocumentPickerViewController
@property(nonatomic, weak) PAL3OriginalDocumentRequest *request;
@end

@interface PAL3OriginalDocumentRequest : NSObject <UIDocumentPickerDelegate, UIAdaptivePresentationControllerDelegate>
@property(nonatomic, copy) NSString *token;
@property(nonatomic) int kind;
// These fields are protected by PAL3StateLock, including all native ABI access.
@property(nonatomic) BOOL released;
@property(nonatomic) BOOL working;
@property(nonatomic) int status;
@property(nonatomic, copy) NSArray<NSString *> *paths;
@property(nonatomic, copy) NSString *error;
@property(nonatomic, strong) NSURL *stageDirectory;
@property(nonatomic, strong) NSURL *tokenDirectory;
@property(nonatomic, strong) NSFileCoordinator *coordinator;
// UIKit ownership below is accessed on the main queue only.
@property(nonatomic, strong) PAL3OriginalDocumentPicker *picker;
@property(nonatomic) BOOL selectionHandled;
@property(nonatomic) BOOL presentationInFlight;
@property(nonatomic) BOOL dismissalInFlight;
@property(nonatomic) BOOL dismissalCheckQueued;
@property(nonatomic) BOOL physicalCheckQueued;
@property(nonatomic) BOOL uiFinished;
@end

static NSLock *PAL3StateLock;
static NSMutableDictionary<NSString *, PAL3OriginalDocumentRequest *> *PAL3Requests;
static NSMutableSet<NSString *> *PAL3UsedTokens;
static PAL3OriginalDocumentRequest *PAL3VisibleLease;
static dispatch_queue_t PAL3FileQueue;

static void PAL3InitializeState(void)
{
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        PAL3StateLock = [[NSLock alloc] init];
        PAL3Requests = [[NSMutableDictionary alloc] init];
        PAL3UsedTokens = [[NSMutableSet alloc] init];
        // Only one unreleased request is admitted. A released provider read
        // may still be unwinding; it must not queue-block its replacement.
        PAL3FileQueue = dispatch_queue_create("Pal3.OriginalDocuments.ReadOnly",
            dispatch_queue_attr_make_with_qos_class(DISPATCH_QUEUE_CONCURRENT, QOS_CLASS_UTILITY, 0));
    });
}

static NSString *PAL3ReadToken(const char *bytes)
{
    if (bytes == NULL)
        return nil;
    size_t size = strnlen(bytes, 129);
    if (size == 0 || size > 128)
        return nil;
    for (size_t index = 0; index < size; index++)
    {
        char value = bytes[index];
        if (!((value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z') ||
              (value >= '0' && value <= '9') || value == '-' || value == '_'))
            return nil;
    }
    return [[NSString alloc] initWithBytes:bytes length:size encoding:NSUTF8StringEncoding];
}

static BOOL PAL3RequestIsCurrentLocked(PAL3OriginalDocumentRequest *request)
{
    return !request.released && PAL3Requests[request.token] == request;
}

static BOOL PAL3RequestIsCancelled(PAL3OriginalDocumentRequest *request)
{
    [PAL3StateLock lock];
    BOOL cancelled = !PAL3RequestIsCurrentLocked(request);
    [PAL3StateLock unlock];
    return cancelled;
}

static NSError *PAL3DocumentError(NSString *message)
{
    return [NSError errorWithDomain:@"Pal3.OriginalDocuments" code:1
                          userInfo:@{NSLocalizedDescriptionKey: message ?: @"Unable to read the selected document."}];
}

static NSError *PAL3POSIXError(NSString *operation)
{
    int value = errno;
    return [NSError errorWithDomain:NSPOSIXErrorDomain code:value
                          userInfo:@{NSLocalizedDescriptionKey:
                              [NSString stringWithFormat:@"%@: %s", operation, strerror(value)]}];
}

static void PAL3Publish(PAL3OriginalDocumentRequest *request, int status,
                        NSArray<NSString *> *paths, NSString *error)
{
    [PAL3StateLock lock];
    if (PAL3RequestIsCurrentLocked(request) && request.status == 0)
    {
        request.status = status;
        request.paths = [paths copy] ?: @[];
        request.error = [error copy];
    }
    [PAL3StateLock unlock];
}

// Never remove a provider URL. These URLs are generated by this request alone.
static void PAL3CleanupStaging(PAL3OriginalDocumentRequest *request)
{
    [PAL3StateLock lock];
    NSURL *directory = request.stageDirectory;
    NSURL *tokenDirectory = request.tokenDirectory;
    request.stageDirectory = nil;
    request.tokenDirectory = nil;
    [PAL3StateLock unlock];
    if (directory != nil)
        [[NSFileManager defaultManager] removeItemAtURL:directory error:nil];
    // rmdir is atomic and removes only an empty token directory. It cannot
    // recursively delete another request or a pre-existing stale child.
    if (tokenDirectory != nil)
        rmdir(tokenDirectory.fileSystemRepresentation);
}

static void PAL3CleanupReleasedIfIdle(PAL3OriginalDocumentRequest *request)
{
    [PAL3StateLock lock];
    BOOL cleanup = request.released && !request.working;
    [PAL3StateLock unlock];
    if (cleanup)
        dispatch_async(PAL3FileQueue, ^{ PAL3CleanupStaging(request); });
}

static void PAL3ClearTerminalPicker(PAL3OriginalDocumentRequest *request)
{
    NSCAssert([NSThread isMainThread], @"Document UI must remain on the main thread.");
    [PAL3StateLock lock];
    BOOL terminal = request.released || request.selectionHandled;
    [PAL3StateLock unlock];
    if (!terminal)
        return;
    request.picker.delegate = nil;
    request.picker.presentationController.delegate = nil;
    request.picker.request = nil;
    // Keep the exact dismiss target until its physical close completes. In
    // particular, Release cannot clear this field and prematurely free a
    // visible lease while the old UIKit transition is still in flight.
    if (request.uiFinished)
        request.picker = nil;
}

static void PAL3FinishUI(PAL3OriginalDocumentRequest *request)
{
    NSCAssert([NSThread isMainThread], @"Document UI must remain on the main thread.");
    if (!request.uiFinished)
    {
        request.uiFinished = YES;
        [PAL3StateLock lock];
        if (PAL3VisibleLease == request)
            PAL3VisibleLease = nil;
        [PAL3StateLock unlock];
    }
    // Physical disappearance does not prove that URL transfer finished. Keep
    // the picker/delegate alive while waiting for an official result; only
    // didPick, WasCancelled, or managed Release ends that business ownership.
    PAL3ClearTerminalPicker(request);
    PAL3CleanupReleasedIfIdle(request);
}

static void PAL3QueueDismissalCheck(PAL3OriginalDocumentRequest *request)
{
    if (request.dismissalCheckQueued || request.uiFinished)
        return;
    request.dismissalCheckQueued = YES;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 50 * NSEC_PER_MSEC), dispatch_get_main_queue(), ^{
        request.dismissalCheckQueued = NO;
        PAL3DismissOwnedPicker(request);
    });
}

static void PAL3PickerDidDisappear(PAL3OriginalDocumentRequest *request)
{
    if (request == nil || request.uiFinished)
        return;
    PAL3OriginalDocumentPicker *picker = request.picker;
    if (!request.presentationInFlight && picker.presentingViewController == nil &&
        !picker.isBeingPresented && !picker.isBeingDismissed)
    {
        PAL3FinishUI(request);
    }
    else if (picker.isBeingDismissed && !request.physicalCheckQueued)
    {
        request.physicalCheckQueued = YES;
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 50 * NSEC_PER_MSEC), dispatch_get_main_queue(), ^{
            request.physicalCheckQueued = NO;
            PAL3PickerDidDisappear(request);
        });
    }
}

static void PAL3DismissOwnedPicker(PAL3OriginalDocumentRequest *request)
{
    NSCAssert([NSThread isMainThread], @"Document UI must remain on the main thread.");
    PAL3ClearTerminalPicker(request);
    if (request.uiFinished)
    {
        PAL3CleanupReleasedIfIdle(request);
        return;
    }
    PAL3OriginalDocumentPicker *picker = request.picker;
    if (request.presentationInFlight || picker.isBeingPresented || picker.isBeingDismissed)
    {
        PAL3QueueDismissalCheck(request);
        return;
    }
    if (picker == nil || picker.presentingViewController == nil)
    {
        PAL3FinishUI(request);
        return;
    }
    if (request.dismissalInFlight)
        return;
    request.dismissalInFlight = YES;
    // Dismiss the captured owned controller, never whichever modal happens
    // to be current when a stale managed release reaches the main queue.
    [picker dismissViewControllerAnimated:YES completion:^{
        request.dismissalInFlight = NO;
        if (picker.presentingViewController == nil)
            PAL3FinishUI(request);
        else
            PAL3QueueDismissalCheck(request);
    }];
}

@implementation PAL3OriginalDocumentPicker
- (void)viewDidDisappear:(BOOL)animated
{
    [super viewDidDisappear:animated];
    PAL3OriginalDocumentRequest *request = self.request;
    dispatch_async(dispatch_get_main_queue(), ^{ PAL3PickerDidDisappear(request); });
}
@end

@implementation PAL3OriginalDocumentRequest
- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls
{
    if (controller != self.picker || self.selectionHandled)
        return;
    self.selectionHandled = YES;
    [PAL3StateLock lock];
    BOOL current = PAL3RequestIsCurrentLocked(self);
    if (current)
        self.working = YES;
    [PAL3StateLock unlock];
    if (current)
    {
        NSArray<NSURL *> *selection = [urls copy];
        dispatch_async(PAL3FileQueue, ^{ PAL3StageSelection(self, selection); });
    }
    PAL3DismissOwnedPicker(self);
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller
{
    if (controller != self.picker || self.selectionHandled)
        return;
    self.selectionHandled = YES;
    PAL3Publish(self, 2, nil, nil);
    PAL3DismissOwnedPicker(self);
}

- (void)presentationControllerDidDismiss:(UIPresentationController *)presentationController
{
    NSCAssert([NSThread isMainThread], @"Document UI must remain on the main thread.");
    if (presentationController.presentedViewController != self.picker)
        return;
    // UIKit calls presentationControllerDidDismiss: only for interactive sheet
    // dismissal (swipe down / tap outside), never for programmatic dismissal
    // after selecting a document. Publish cancellation if no result arrived yet,
    // without touching an already-chosen URL transfer.
    if (!self.selectionHandled)
    {
        self.selectionHandled = YES;
        PAL3Publish(self, 2, nil, nil);
    }
    PAL3FinishUI(self);
}
@end

static UIViewController *PAL3FindPresenter(void)
{
    UIApplication *application = [UIApplication sharedApplication];
    if (application.applicationState != UIApplicationStateActive)
        return nil;
    UIWindow *window = nil;
    for (UIScene *scene in application.connectedScenes)
    {
        if (scene.activationState != UISceneActivationStateForegroundActive || ![scene isKindOfClass:[UIWindowScene class]])
            continue;
        for (UIWindow *candidate in ((UIWindowScene *)scene).windows)
        {
            if (candidate.isKeyWindow)
            {
                window = candidate;
                break;
            }
        }
        if (window != nil)
            break;
    }
    // Unity may use the application-delegate window without a scene manifest.
    // Do not require UIScene adoption just to present the system picker.
    if (window == nil && [application.delegate respondsToSelector:@selector(window)])
        window = application.delegate.window;
    UIViewController *presenter = window.rootViewController;
    while (presenter.presentedViewController != nil && !presenter.presentedViewController.isBeingDismissed)
        presenter = presenter.presentedViewController;
    if (presenter == nil || presenter.viewIfLoaded.window == nil || presenter.isBeingDismissed ||
        [presenter isKindOfClass:[UIAlertController class]] || [presenter isKindOfClass:[UIDocumentPickerViewController class]])
        return nil;
    return presenter;
}

static void PAL3PresentRequest(PAL3OriginalDocumentRequest *request)
{
    if (PAL3RequestIsCancelled(request))
    {
        PAL3FinishUI(request);
        return;
    }
    UIViewController *presenter = PAL3FindPresenter();
    if (presenter == nil)
    {
        PAL3Publish(request, 3, nil, @"No active iOS window can present the document picker.");
        PAL3FinishUI(request);
        return;
    }
    @try
    {
        // UTTypeData also admits providers which do not advertise a custom
        // ARC/REG UTI. Strict extension/count rules still run on the worker.
        NSArray<UTType *> *contentTypes = request.kind == PAL3DocumentKindGameDataFolder
            ? @[UTTypeFolder, UTTypeZIP]
            : request.kind == PAL3DocumentKindSave ? @[UTTypeData, UTTypeFolder] : @[UTTypeData];
        PAL3OriginalDocumentPicker *picker = [[PAL3OriginalDocumentPicker alloc]
            initForOpeningContentTypes:contentTypes asCopy:NO];
        request.picker = picker;
        picker.request = request;
        picker.delegate = request;
        picker.allowsMultipleSelection = request.kind == PAL3DocumentKindSave;
        picker.modalPresentationStyle = UIModalPresentationFormSheet;
        picker.presentationController.delegate = request;
        request.presentationInFlight = YES;
        [presenter presentViewController:picker animated:YES completion:^{
            request.presentationInFlight = NO;
            if (PAL3RequestIsCancelled(request) || request.selectionHandled)
                PAL3DismissOwnedPicker(request);
        }];
        // UIKit can defer attachment until after this call returns. Keep the
        // request pending through that transition instead of rejecting a picker
        // which is about to appear (notably on recent iOS versions).
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
            if (request.presentationInFlight && picker.presentingViewController == nil &&
                picker.viewIfLoaded.window == nil && !picker.isBeingPresented)
            {
                request.presentationInFlight = NO;
                PAL3Publish(request, 3, nil, @"iOS did not present the document picker.");
                PAL3DismissOwnedPicker(request);
            }
        });
    }
    @catch (NSException *exception)
    {
        request.presentationInFlight = NO;
        PAL3Publish(request, 3, nil, exception.reason ?: @"Unable to present the document picker.");
        PAL3DismissOwnedPicker(request);
    }
}

static BOOL PAL3ValidateSelection(PAL3OriginalDocumentRequest *request, NSArray<NSURL *> *urls,
                                 NSError **error)
{
    NSUInteger maximum = request.kind == 0 ? 2 : 1;
    if (urls.count == 0 || urls.count > maximum)
    {
        *error = PAL3DocumentError(@"请选择一个存档和可选的 JPEG 配图。批量导入请选择文件夹，解锁记录仅支持单个文件。");
        return NO;
    }
    NSUInteger archives = 0;
    NSUInteger images = 0;
    NSMutableSet<NSString *> *names = [[NSMutableSet alloc] init];
    for (NSURL *url in urls)
    {
        if (![url isKindOfClass:[NSURL class]] || !url.isFileURL)
        {
            *error = PAL3DocumentError(@"The selected provider did not return a file URL.");
            return NO;
        }
        NSString *name = url.lastPathComponent;
        if (name.length == 0 || [name isEqualToString:@"."] || [name isEqualToString:@".."] ||
            [name rangeOfCharacterFromSet:[NSCharacterSet characterSetWithCharactersInString:@"/\\"]].location != NSNotFound ||
            [name rangeOfCharacterFromSet:[NSCharacterSet controlCharacterSet]].location != NSNotFound)
        {
            *error = PAL3DocumentError(@"The selected file has an unsafe filename.");
            return NO;
        }
        NSString *key = name.precomposedStringWithCanonicalMapping.lowercaseString;
        if ([names containsObject:key])
        {
            *error = PAL3DocumentError(@"Selected files have colliding filenames.");
            return NO;
        }
        [names addObject:key];
        NSString *extension = name.pathExtension.lowercaseString;
        if (request.kind == PAL3DocumentKindPlugin)
        {
            if (![extension isEqualToString:@"pal3pack"])
            {
                *error = PAL3DocumentError(@"请选择一个 .pal3pack 文件。");
                return NO;
            }
            archives++;
        }
        else if (request.kind == 1)
        {
            if (![extension isEqualToString:@"reg"] && ![extension isEqualToString:@"txt"])
            {
                *error = PAL3DocumentError(@"Unlock import requires one REG or TXT file.");
                return NO;
            }
        }
        else if ([extension isEqualToString:@"arc"] || ((request.kind == 0 || request.kind == 2) && [extension isEqualToString:@"save"]))
            archives++;
        else if (request.kind == 0 && ([extension isEqualToString:@"jpg"] || [extension isEqualToString:@"jpeg"]))
            images++;
        else
        {
            *error = PAL3DocumentError(@"请选择 ARC 或 SAVE 存档，可同时选择对应的 JPEG 配图。");
            return NO;
        }
    }
    if (request.kind != 1 && (archives != 1 || images > 1))
    {
        *error = PAL3DocumentError(@"请选择一个 ARC 或 SAVE 存档。批量导入请选择文件夹。");
        return NO;
    }
    return YES;
}

static BOOL PAL3CopyCoordinatedFileWithMode(PAL3OriginalDocumentRequest *request, NSURL *source,
                                           NSURL *destination, uint64_t maximum, mode_t finalMode,
                                           uint64_t *copiedBytes, NSError **error)
{
    if (copiedBytes != NULL)
        *copiedBytes = 0;
    int input = open(source.fileSystemRepresentation, O_RDONLY | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK);
    if (input < 0)
    {
        *error = PAL3POSIXError(@"Cannot open the selected document");
        return NO;
    }
    int output = -1;
    BOOL success = NO;
    uint64_t total = 0;
    do
    {
        struct stat attributes;
        if (fstat(input, &attributes) != 0)
        {
            *error = PAL3POSIXError(@"Cannot inspect the selected document");
            break;
        }
        if (!S_ISREG(attributes.st_mode) || attributes.st_size < 0 || (uint64_t)attributes.st_size > maximum)
        {
            *error = PAL3DocumentError(@"The selected document is not a regular file within the import size limit.");
            break;
        }
        output = open(destination.fileSystemRepresentation, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC | O_NOFOLLOW, 0600);
        if (output < 0)
        {
            *error = PAL3POSIXError(@"Cannot create the private staging file");
            break;
        }
        uint8_t buffer[64 * 1024];
        while (!PAL3RequestIsCancelled(request))
        {
            size_t remaining = (size_t)MIN((uint64_t)sizeof(buffer), maximum - total + 1);
            ssize_t count = read(input, buffer, remaining);
            if (count < 0)
            {
                if (errno == EINTR)
                    continue;
                *error = PAL3POSIXError(@"Cannot read the selected document");
                break;
            }
            if (count == 0)
            {
                success = YES;
                break;
            }
            if ((uint64_t)count > maximum - total)
            {
                *error = PAL3DocumentError(@"The selected document grew beyond the import size limit.");
                break;
            }
            size_t written = 0;
            while (written < (size_t)count && !PAL3RequestIsCancelled(request))
            {
                ssize_t step = write(output, buffer + written, (size_t)count - written);
                if (step < 0 && errno == EINTR)
                    continue;
                if (step <= 0)
                {
                    *error = PAL3POSIXError(@"Cannot write the private staging file");
                    break;
                }
                written += (size_t)step;
            }
            if (written != (size_t)count)
                break;
            total += (uint64_t)count;
        }
        if (PAL3RequestIsCancelled(request))
        {
            success = NO;
            *error = PAL3DocumentError(@"Document import was cancelled.");
        }
        if (success && fchmod(output, finalMode) != 0)
        {
            success = NO;
            *error = PAL3POSIXError(@"Cannot protect the staged document");
        }
    }
    while (NO);
    if (output >= 0 && close(output) != 0 && success)
    {
        success = NO;
        *error = PAL3POSIXError(@"Cannot close the staged document");
    }
    close(input);
    if (!success)
        [[NSFileManager defaultManager] removeItemAtURL:destination error:nil];
    else if (copiedBytes != NULL)
        *copiedBytes = total;
    return success;
}

static BOOL PAL3CopyCoordinatedFile(PAL3OriginalDocumentRequest *request, NSURL *source,
                                   NSURL *destination, uint64_t maximum, NSError **error)
{
    return PAL3CopyCoordinatedFileWithMode(request, source, destination, maximum, 0400, NULL, error);
}

static BOOL PAL3ReadGameDataFile(PAL3OriginalDocumentRequest *request, NSURL *source,
                                 NSURL *destination, uint64_t maximum, uint64_t *copiedBytes,
                                 NSError **error)
{
    BOOL scoped = NO;
    NSFileCoordinator *coordinator = nil;
    __block BOOL copied = NO;
    __block BOOL accessed = NO;
    __block uint64_t fileBytes = 0;
    __block NSError *readError = nil;
    NSError *coordinationError = nil;
    @try
    {
        scoped = [source startAccessingSecurityScopedResource];
        coordinator = [[NSFileCoordinator alloc] initWithFilePresenter:nil];
        [PAL3StateLock lock];
        request.coordinator = coordinator;
        BOOL cancelled = !PAL3RequestIsCurrentLocked(request);
        [PAL3StateLock unlock];
        if (!cancelled)
        {
            // Do not resolve symbolic links when staging external game data folders.
            [coordinator coordinateReadingItemAtURL:source
                options:NSFileCoordinatorReadingWithoutChanges
                error:&coordinationError byAccessor:^(NSURL *coordinatedURL) {
                    accessed = YES;
                    if (!PAL3RequestIsCancelled(request))
                        copied = PAL3CopyCoordinatedFileWithMode(
                            request, coordinatedURL, destination, maximum, 0600, &fileBytes, &readError);
                }];
        }
    }
    @catch (NSException *exception)
    {
        readError = PAL3DocumentError(exception.reason);
    }
    @finally
    {
        [PAL3StateLock lock];
        if (request.coordinator == coordinator)
            request.coordinator = nil;
        [PAL3StateLock unlock];
        if (scoped)
            [source stopAccessingSecurityScopedResource];
    }
    if (!copied || coordinationError != nil)
    {
        [[NSFileManager defaultManager] removeItemAtURL:destination error:nil];
        *error = coordinationError ?: readError ?: PAL3DocumentError(accessed
            ? @"已取消复制游戏数据目录。" : @"文件提供方未能提供所选游戏数据文件。");
        return NO;
    }
    if (copiedBytes != NULL)
        *copiedBytes = fileBytes;
    return YES;
}

static BOOL PAL3ReadDocument(PAL3OriginalDocumentRequest *request, NSURL *source,
                            NSURL *destination, uint64_t maximum, NSError **error)
{
    BOOL scoped = NO;
    // A false return is also valid for an already-accessible local file.
    // Always attempt its coordinated read; stop only a scope we acquired.
    NSFileCoordinator *coordinator = nil;
    __block BOOL copied = NO;
    __block BOOL accessed = NO;
    __block NSError *readError = nil;
    NSError *coordinationError = nil;
    @try
    {
        scoped = [source startAccessingSecurityScopedResource];
        coordinator = [[NSFileCoordinator alloc] initWithFilePresenter:nil];
        [PAL3StateLock lock];
        request.coordinator = coordinator;
        BOOL cancelled = !PAL3RequestIsCurrentLocked(request);
        [PAL3StateLock unlock];
        if (!cancelled)
        {
            [coordinator coordinateReadingItemAtURL:source
                options:NSFileCoordinatorReadingWithoutChanges | NSFileCoordinatorReadingResolvesSymbolicLink
                error:&coordinationError byAccessor:^(NSURL *coordinatedURL) {
                    accessed = YES;
                    if (!PAL3RequestIsCancelled(request))
                        copied = PAL3CopyCoordinatedFile(request, coordinatedURL, destination, maximum, &readError);
                }];
        }
    }
    @catch (NSException *exception)
    {
        readError = PAL3DocumentError(exception.reason);
    }
    @finally
    {
        [PAL3StateLock lock];
        if (request.coordinator == coordinator)
            request.coordinator = nil;
        [PAL3StateLock unlock];
        if (scoped)
            [source stopAccessingSecurityScopedResource];
    }
    if (!copied || coordinationError != nil)
    {
        [[NSFileManager defaultManager] removeItemAtURL:destination error:nil];
        *error = coordinationError ?: readError ?: PAL3DocumentError(accessed
            ? @"Document import was cancelled." : @"The file provider did not supply the selected document.");
        return NO;
    }
    return YES;
}

// The selected folder's security scope is held by PAL3StageSelection until
// enumeration and all coordinated reads have completed. Copy only import data;
// never follow aliases/symlinks into an unselected directory.
static BOOL PAL3StageFolder(PAL3OriginalDocumentRequest *request, NSURL *source, NSURL *destination, NSError **error)
{
    NSMutableArray<NSURL *> *files = [[NSMutableArray alloc] init];
    __block NSError *enumerationError = nil;
    __block NSUInteger archives = 0;
    __block NSString *prefix = nil;
    NSFileCoordinator *coordinator = [[NSFileCoordinator alloc] initWithFilePresenter:nil];
    [PAL3StateLock lock];
    BOOL cancelled = !PAL3RequestIsCurrentLocked(request);
    if (!cancelled)
        request.coordinator = coordinator;
    [PAL3StateLock unlock];
    if (cancelled)
    {
        *error = PAL3DocumentError(@"Document import was cancelled.");
        return NO;
    }
    [coordinator coordinateReadingItemAtURL:source options:NSFileCoordinatorReadingWithoutChanges
        error:&enumerationError byAccessor:^(NSURL *folder) {
            NSURL *canonicalFolder = folder.URLByResolvingSymlinksInPath.URLByStandardizingPath;
            prefix = [canonicalFolder.path stringByAppendingString:@"/"];
            NSDirectoryEnumerator<NSURL *> *enumerator = [[NSFileManager defaultManager] enumeratorAtURL:canonicalFolder
                includingPropertiesForKeys:@[NSURLIsSymbolicLinkKey, NSURLIsRegularFileKey]
                options:0 errorHandler:^BOOL(NSURL *url, NSError *failure) {
                    (void)url;
                    enumerationError = failure;
                    return NO;
                }];
            for (NSURL *file in enumerator)
            {
                if (PAL3RequestIsCancelled(request))
                {
                    enumerationError = PAL3DocumentError(@"Document import was cancelled.");
                    break;
                }
                if ([file.lastPathComponent hasPrefix:@"._"] || [file.lastPathComponent isEqualToString:@"__MACOSX"])
                {
                    [enumerator skipDescendants];
                    continue;
                }
                NSNumber *link = nil;
                NSNumber *regular = nil;
                if (![file getResourceValue:&link forKey:NSURLIsSymbolicLinkKey error:&enumerationError] ||
                    ![file getResourceValue:&regular forKey:NSURLIsRegularFileKey error:&enumerationError])
                    break;
                if (link.boolValue)
                {
                    [enumerator skipDescendants];
                    continue;
                }
                if (!regular.boolValue)
                    continue;
                NSString *extension = file.pathExtension.lowercaseString;
                BOOL archive = [extension isEqualToString:@"arc"] || [extension isEqualToString:@"save"];
                if (!archive && ![extension isEqualToString:@"jpg"] && ![extension isEqualToString:@"jpeg"])
                    continue;
                if (archive)
                    archives++;
                if (archives > 1024 || files.count >= 4096)
                {
                    enumerationError = PAL3DocumentError(@"文件夹包含过多存档或截图（最多 1024 个存档）。");
                    break;
                }
                [files addObject:file];
            }
        }];
    [PAL3StateLock lock];
    if (request.coordinator == coordinator)
        request.coordinator = nil;
    [PAL3StateLock unlock];
    if (enumerationError != nil || archives == 0)
    {
        *error = enumerationError ?: PAL3DocumentError(@"所选文件夹中没有 .arc 或 .save 存档。");
        return NO;
    }
    uint64_t total = 0;
    for (NSURL *file in files)
    {
        NSURL *canonicalFile = file.URLByResolvingSymlinksInPath.URLByStandardizingPath;
        if (PAL3RequestIsCancelled(request) || ![canonicalFile.path hasPrefix:prefix])
        {
            *error = PAL3DocumentError(@"无法读取所选存档文件夹。");
            return NO;
        }
        NSString *relative = [canonicalFile.path substringFromIndex:prefix.length];
        NSURL *target = [destination URLByAppendingPathComponent:relative];
        if (![[NSFileManager defaultManager] createDirectoryAtURL:target.URLByDeletingLastPathComponent
            withIntermediateDirectories:YES attributes:@{NSFilePosixPermissions: @0700} error:error])
            return NO;
        BOOL archive = [file.pathExtension.lowercaseString isEqualToString:@"arc"] || [file.pathExtension.lowercaseString isEqualToString:@"save"];
        NSError *fileError = nil;
        if (!PAL3ReadDocument(request, file, target, archive ? 16 * 1024 * 1024 : 128 * 1024, &fileError))
        {
            if (!archive)
                continue;
            *error = fileError;
            return NO;
        }
        NSNumber *size = nil;
        if (![target getResourceValue:&size forKey:NSURLFileSizeKey error:error])
            return NO;
        total += size.unsignedLongLongValue;
        if (total > 256ULL * 1024 * 1024)
        {
            *error = PAL3DocumentError(@"文件夹中的存档和截图总大小超过 256 MiB。");
            return NO;
        }
    }
    return YES;
}

static BOOL PAL3StageGameDataFolder(PAL3OriginalDocumentRequest *request, NSURL *source,
                                    NSURL *destination, NSError **error)
{
    NSMutableArray<NSURL *> *files = [[NSMutableArray alloc] init];
    NSMutableArray<NSString *> *relativePaths = [[NSMutableArray alloc] init];
    __block NSError *enumerationError = nil;
    __block BOOL hasBaseData = NO;
    __block BOOL hasMusic = NO;
    NSFileCoordinator *coordinator = [[NSFileCoordinator alloc] initWithFilePresenter:nil];
    [PAL3StateLock lock];
    BOOL cancelled = !PAL3RequestIsCurrentLocked(request);
    if (!cancelled)
        request.coordinator = coordinator;
    [PAL3StateLock unlock];
    if (cancelled)
    {
        *error = PAL3DocumentError(@"已取消复制游戏数据目录。");
        return NO;
    }
    [coordinator coordinateReadingItemAtURL:source options:NSFileCoordinatorReadingWithoutChanges
        error:&enumerationError byAccessor:^(NSURL *folder) {
            NSURL *canonicalFolder = folder.URLByResolvingSymlinksInPath.URLByStandardizingPath;
            NSString *prefix = [canonicalFolder.path stringByAppendingString:@"/"];
            NSDirectoryEnumerator<NSURL *> *enumerator = [[NSFileManager defaultManager] enumeratorAtURL:canonicalFolder
                includingPropertiesForKeys:@[NSURLIsSymbolicLinkKey, NSURLIsRegularFileKey]
                options:0 errorHandler:^BOOL(NSURL *url, NSError *failure) {
                    (void)url;
                    enumerationError = failure;
                    return NO;
                }];
            for (NSURL *file in enumerator)
            {
                if (PAL3RequestIsCancelled(request))
                {
                    enumerationError = PAL3DocumentError(@"已取消复制游戏数据目录。");
                    break;
                }
                NSString *name = file.lastPathComponent;
                if ([name hasPrefix:@"._"] || [name isEqualToString:@"__MACOSX"] || [name isEqualToString:@".DS_Store"])
                {
                    [enumerator skipDescendants];
                    continue;
                }
                NSNumber *link = nil;
                NSNumber *regular = nil;
                if (![file getResourceValue:&link forKey:NSURLIsSymbolicLinkKey error:&enumerationError] ||
                    ![file getResourceValue:&regular forKey:NSURLIsRegularFileKey error:&enumerationError])
                    break;
                if (link.boolValue)
                {
                    // Never traverse symlinks outside the user-selected folder.
                    [enumerator skipDescendants];
                    continue;
                }
                NSURL *canonicalFile = file.URLByResolvingSymlinksInPath.URLByStandardizingPath;
                if (![canonicalFile.path hasPrefix:prefix])
                {
                    [enumerator skipDescendants];
                    continue;
                }
                NSString *relative = [canonicalFile.path substringFromIndex:prefix.length];
                NSArray<NSString *> *components = [relative pathComponents];
                if (components.count == 0 || components.count > PAL3GameDataMaxDepth)
                {
                    enumerationError = PAL3DocumentError(@"所选游戏数据目录嵌套层级超过限制。");
                    break;
                }
                BOOL unsafe = NO;
                for (NSString *component in components)
                {
                    if (component.length == 0 || [component isEqualToString:@"."] || [component isEqualToString:@".."] ||
                        [component rangeOfCharacterFromSet:[NSCharacterSet characterSetWithCharactersInString:@"/\\"]].location != NSNotFound ||
                        [component rangeOfCharacterFromSet:[NSCharacterSet controlCharacterSet]].location != NSNotFound)
                    {
                        unsafe = YES;
                        break;
                    }
                }
                if (unsafe)
                {
                    enumerationError = PAL3DocumentError(@"所选游戏数据目录包含非法文件名。");
                    break;
                }
                if (!regular.boolValue)
                    continue;
                if (files.count >= PAL3GameDataMaxFiles)
                {
                    enumerationError = PAL3DocumentError(@"所选文件夹包含过多文件（超过 16384 个上限）。");
                    break;
                }
                NSString *lowerRelative = relative.lowercaseString;
                if ([lowerRelative isEqualToString:@"basedata/basedata.cpk"])
                    hasBaseData = YES;
                else if ([lowerRelative isEqualToString:@"music/music.cpk"])
                    hasMusic = YES;
                [files addObject:file];
                [relativePaths addObject:relative];
            }
        }];
    [PAL3StateLock lock];
    if (request.coordinator == coordinator)
        request.coordinator = nil;
    [PAL3StateLock unlock];
    if (enumerationError != nil)
    {
        *error = enumerationError;
        return NO;
    }
    if (files.count == 0 || !hasBaseData || !hasMusic)
    {
        *error = PAL3DocumentError(@"所选文件夹缺少必要的原版游戏数据（basedata/basedata.cpk 或 music/music.cpk），请选择原始游戏根目录。");
        return NO;
    }
    uint64_t total = 0;
    for (NSUInteger index = 0; index < files.count; index++)
    {
        if (PAL3RequestIsCancelled(request))
        {
            *error = PAL3DocumentError(@"已取消复制游戏数据目录。");
            return NO;
        }
        NSURL *file = files[index];
        NSString *relative = relativePaths[index];
        NSURL *target = [destination URLByAppendingPathComponent:relative];
        if (![[NSFileManager defaultManager] createDirectoryAtURL:target.URLByDeletingLastPathComponent
            withIntermediateDirectories:YES attributes:@{NSFilePosixPermissions: @0700} error:error])
            return NO;
        uint64_t copiedBytes = 0;
        NSError *fileError = nil;
        uint64_t maximum = MIN(PAL3GameDataMaxFileBytes, PAL3GameDataMaxTotalBytes - total);
        if (!PAL3ReadGameDataFile(request, file, target, maximum, &copiedBytes, &fileError))
        {
            *error = fileError;
            return NO;
        }
        if (copiedBytes > PAL3GameDataMaxTotalBytes - total)
        {
            *error = PAL3DocumentError(@"所选游戏数据目录总大小超过 8 GiB 上限。");
            return NO;
        }
        total += copiedBytes;
    }
    return YES;
}

static void PAL3StageSelection(PAL3OriginalDocumentRequest *request, NSArray<NSURL *> *urls)
{
    @autoreleasepool
    {
        NSError *error = nil;
        NSMutableArray<NSString *> *paths = [[NSMutableArray alloc] init];
        BOOL success = NO;
        NSURL *selectedFolder = nil;
        NSURL *selectedArchive = nil;
        BOOL scoped = NO;
        @try
        {
            if (request.kind == PAL3DocumentKindGameDataFolder)
            {
                if (urls.count != 1 || ![urls.firstObject isKindOfClass:[NSURL class]] || !urls.firstObject.isFileURL)
                {
                    error = PAL3DocumentError(@"请选择游戏数据文件夹或 ZIP 压缩包。");
                }
                else
                {
                    scoped = [urls.firstObject startAccessingSecurityScopedResource];
                    NSNumber *isDirectory = nil;
                    [urls.firstObject getResourceValue:&isDirectory forKey:NSURLIsDirectoryKey error:nil];
                    if (isDirectory.boolValue)
                        selectedFolder = urls.firstObject;
                    else if ([urls.firstObject.pathExtension.lowercaseString isEqualToString:@"zip"])
                        selectedArchive = urls.firstObject;
                    else
                        error = PAL3DocumentError(@"请选择游戏数据文件夹或 ZIP 压缩包。");
                }
            }
            else if (request.kind == PAL3DocumentKindSave && urls.count == 1)
            {
                scoped = [urls.firstObject startAccessingSecurityScopedResource];
                NSNumber *isDirectory = nil;
                [urls.firstObject getResourceValue:&isDirectory forKey:NSURLIsDirectoryKey error:nil];
                if (isDirectory.boolValue)
                    selectedFolder = urls.firstObject;
            }
            if (!PAL3RequestIsCancelled(request) &&
                ((request.kind == PAL3DocumentKindGameDataFolder && (selectedFolder != nil || selectedArchive != nil)) ||
                 (request.kind != PAL3DocumentKindGameDataFolder && (selectedFolder != nil || PAL3ValidateSelection(request, urls, &error)))))
            {
                NSURL *root = [[NSURL fileURLWithPath:NSTemporaryDirectory() isDirectory:YES]
                    URLByAppendingPathComponent:@"PAL3OriginalDocuments" isDirectory:YES];
                NSURL *tokenDirectory = [root URLByAppendingPathComponent:request.token isDirectory:YES];
                NSURL *directory = [tokenDirectory URLByAppendingPathComponent:[NSUUID UUID].UUIDString isDirectory:YES];
                [PAL3StateLock lock];
                request.tokenDirectory = tokenDirectory;
                request.stageDirectory = directory;
                [PAL3StateLock unlock];
                success = [[NSFileManager defaultManager] createDirectoryAtURL:directory
                    withIntermediateDirectories:YES attributes:@{NSFilePosixPermissions: @0700} error:&error];
                if (success && selectedArchive != nil)
                {
                    // The archive may exceed the per-file limit of its individual entries.
                    NSURL *target = [directory URLByAppendingPathComponent:@"GameData.zip"];
                    success = PAL3ReadGameDataFile(request, selectedArchive, target, PAL3GameDataMaxTotalBytes, NULL, &error);
                    if (success)
                        [paths addObject:target.path];
                }
                else if (success && selectedFolder != nil)
                {
                    success = request.kind == PAL3DocumentKindGameDataFolder
                        ? PAL3StageGameDataFolder(request, selectedFolder, directory, &error)
                        : PAL3StageFolder(request, selectedFolder, directory, &error);
                    if (success)
                        [paths addObject:directory.path];
                }
                else if (success)
                {
                    // Preallocate ALL names before reading. An unreadable
                    // optional JPEG still has a returned (nonexistent) path,
                    // so managed pairing can reject its mismatched filename.
                    for (NSURL *source in urls)
                        [paths addObject:[directory URLByAppendingPathComponent:source.lastPathComponent].path];
                    for (NSUInteger index = 0; index < urls.count; index++)
                    {
                        if (PAL3RequestIsCancelled(request))
                        {
                            success = NO;
                            break;
                        }
                        NSURL *source = urls[index];
                        BOOL image = request.kind == PAL3DocumentKindSave && ![source.pathExtension.lowercaseString isEqualToString:@"arc"] && ![source.pathExtension.lowercaseString isEqualToString:@"save"];
                        uint64_t maximum = request.kind == PAL3DocumentKindPlugin ? 64 * 1024 * 1024 : image ? 128 * 1024 : request.kind == PAL3DocumentKindUnlocks ? 1024 * 1024 : 16 * 1024 * 1024;
                        NSError *fileError = nil;
                        BOOL copied = PAL3ReadDocument(request, source,
                            [NSURL fileURLWithPath:paths[index]], maximum, &fileError);
                        if (!copied && !image)
                        {
                            success = NO;
                            error = fileError;
                            break;
                        }
                    }
                }
            }
        }
        @catch (NSException *exception)
        {
            success = NO;
            error = PAL3DocumentError(exception.reason);
        }
        if (scoped)
            [urls.firstObject stopAccessingSecurityScopedResource];
        BOOL cancelled = PAL3RequestIsCancelled(request);
        if (!success || cancelled)
            PAL3CleanupStaging(request);
        [PAL3StateLock lock];
        request.working = NO;
        if (PAL3RequestIsCurrentLocked(request) && request.status == 0)
        {
            request.status = success ? 1 : 3;
            request.paths = success ? [paths copy] : @[];
            request.error = success ? nil : error.localizedDescription ?: @"Unable to stage the selected documents.";
        }
        BOOL released = request.released;
        [PAL3StateLock unlock];
        // Release can race the preceding cancellation snapshot. Recheck after
        // marking the worker idle; no released worker may leave files behind.
        if (released)
            PAL3CleanupStaging(request);
    }
}

extern "C" __attribute__((visibility("default"))) int PAL3OriginalDocumentsOpen(const char *token, int kind)
{
    @autoreleasepool
    {
        PAL3InitializeState();
        NSString *key = PAL3ReadToken(token);
        BOOL validKind = (kind >= PAL3DocumentKindSave && kind <= PAL3DocumentKindCompletion) ||
            kind == PAL3DocumentKindGameDataFolder || kind == PAL3DocumentKindPlugin;
        if (key == nil || !validKind)
            return 0;
        if (@available(iOS 15.0, *))
        {
            [PAL3StateLock lock];
            NSString *usedKey = key.lowercaseString;
            if (PAL3VisibleLease != nil || PAL3Requests.count != 0 || [PAL3UsedTokens containsObject:usedKey])
            {
                [PAL3StateLock unlock];
                return 0;
            }
            PAL3OriginalDocumentRequest *request = [[PAL3OriginalDocumentRequest alloc] init];
            request.token = key;
            request.kind = kind;
            request.paths = @[];
            PAL3Requests[key] = request;
            [PAL3UsedTokens addObject:usedKey];
            PAL3VisibleLease = request;
            [PAL3StateLock unlock];
            dispatch_async(dispatch_get_main_queue(), ^{ PAL3PresentRequest(request); });
            return 1;
        }
        return 0;
    }
}

extern "C" __attribute__((visibility("default"))) char *PAL3OriginalDocumentsCopyResult(const char *token)
{
    @autoreleasepool
    {
        PAL3InitializeState();
        NSString *key = PAL3ReadToken(token);
        if (key == nil)
            return NULL;
        [PAL3StateLock lock];
        PAL3OriginalDocumentRequest *request = PAL3Requests[key];
        NSMutableDictionary *snapshot = nil;
        if (request != nil && PAL3RequestIsCurrentLocked(request))
        {
            snapshot = [@{@"status": @(request.status), @"paths": request.paths ?: @[]} mutableCopy];
            if (request.error != nil)
                snapshot[@"error"] = request.error;
        }
        [PAL3StateLock unlock];
        if (snapshot == nil)
            return NULL; // Includes released tokens: never fabricate a result.
        NSData *data = [NSJSONSerialization dataWithJSONObject:snapshot options:0 error:nil];
        if (data == nil || data.length == SIZE_MAX)
            return NULL;
        char *result = (char *)malloc(data.length + 1);
        if (result != NULL)
        {
            memcpy(result, data.bytes, data.length);
            result[data.length] = '\0';
        }
        return result;
    }
}

extern "C" __attribute__((visibility("default"))) void PAL3OriginalDocumentsFree(void *bytes)
{
    free(bytes);
}

extern "C" __attribute__((visibility("default"))) void PAL3OriginalDocumentsRelease(const char *token)
{
    @autoreleasepool
    {
        PAL3InitializeState();
        NSString *key = PAL3ReadToken(token);
        if (key == nil)
            return;
        [PAL3StateLock lock];
        PAL3OriginalDocumentRequest *request = PAL3Requests[key];
        NSFileCoordinator *coordinator = nil;
        if (request != nil)
        {
            request.released = YES;
            [PAL3Requests removeObjectForKey:key];
            coordinator = request.coordinator;
        }
        [PAL3StateLock unlock];
        if (request == nil)
            return;
        [coordinator cancel];
        dispatch_async(dispatch_get_main_queue(), ^{ PAL3DismissOwnedPicker(request); });
        PAL3CleanupReleasedIfIdle(request);
    }
}

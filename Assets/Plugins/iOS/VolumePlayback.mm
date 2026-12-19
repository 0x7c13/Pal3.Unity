// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#import <AVFoundation/AVFoundation.h>
#import <UIKit/UIKit.h>

// A foreground volume adjustment opts in for the rest of this process.
// Unity still owns session activation, suspension and the mixer.
@interface PAL3VolumePlayback : NSObject
@property (atomic) NSUInteger activation;
@end

@implementation PAL3VolumePlayback
{
    BOOL _playbackAllowed;
    NSString *_outputUID;
    float _volume;
}

+ (void)load
{
    dispatch_async(dispatch_get_main_queue(), ^{
        static PAL3VolumePlayback *listener;
        listener = [PAL3VolumePlayback new];
        [listener start];
    });
}

- (void)start
{
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(sessionChanged:) name:UIApplicationDidBecomeActiveNotification object:nil];
    [center addObserver:self selector:@selector(sessionChanged:) name:AVAudioSessionRouteChangeNotification object:nil];
    [AVAudioSession.sharedInstance addObserver:self forKeyPath:@"outputVolume" options:NSKeyValueObservingOptionNew context:nullptr];
    [self updatePlayback:nil];
}

- (void)sessionChanged:(NSNotification *)notification
{
    // Refresh the baseline on return. A category notification on the same
    // output must not consume a volume change already queued by KVO.
    if ([notification.name isEqualToString:UIApplicationDidBecomeActiveNotification])
    {
        self.activation++;
        _outputUID = nil;
        [self updatePlayback:nil];
        return;
    }
    dispatch_async(dispatch_get_main_queue(), ^{
        [self updatePlayback:nil];
    });
}

- (void)observeValueForKeyPath:(NSString *)keyPath ofObject:(id)object
                       change:(NSDictionary *)change context:(void *)context
{
    // A KVO callback can be queued on the audio thread before foregrounding.
    // Do not compare it against the next activation's volume baseline.
    NSUInteger activation = self.activation;
    NSNumber *volume = change[NSKeyValueChangeNewKey];
    dispatch_async(dispatch_get_main_queue(), ^{
        if (activation == self.activation)
            [self updatePlayback:volume];
    });
}

- (void)updatePlayback:(NSNumber *)volume
{
    if (UIApplication.sharedApplication.applicationState != UIApplicationStateActive)
        return;

    AVAudioSession *session = AVAudioSession.sharedInstance;
    if (!_playbackAllowed)
    {
        // A new device's saved level is not a volume key press.
        NSString *uid = session.currentRoute.outputs.firstObject.UID;
        if (!uid.length || ![uid isEqualToString:_outputUID])
        {
            _outputUID = [uid copy];
            _volume = session.outputVolume;
            return;
        }
        if (!volume || volume.floatValue == _volume)
            return;
        _playbackAllowed = YES;
    }

    AVAudioSessionCategory category = session.category;
    if (![category isEqualToString:AVAudioSessionCategoryAmbient] &&
        ![category isEqualToString:AVAudioSessionCategorySoloAmbient])
        return;

    NSError *error = nil;
    if (![session setCategory:AVAudioSessionCategoryPlayback
                  withOptions:AVAudioSessionCategoryOptionMixWithOthers error:&error])
        NSLog(@"[PAL3] Could not enable media playback: %@", error);
}
@end

#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <QuartzCore/QuartzCore.h>
#import <math.h>
#import <arpa/inet.h>
#import <netinet/in.h>
#import <netinet/tcp.h>
#import <sys/socket.h>
#import <unistd.h>

#import "FBApplication.h"
#import "FBConfiguration.h"
#import "FBKeyboard.h"
#import "XCEventGenerator.h"
#import "XCUICoordinate.h"
#import "XCUIDevice.h"

static const uint32_t kFCMagic = 0x57444136; // WDA6
static const uint8_t kFCVersion = 1;
static const uint16_t kFCDefaultPort = 9203;
static const uint32_t kFCMaxPayload = 1024 * 1024;

typedef NS_ENUM(uint8_t, FCCommand) {
  FCCommandHello = 0x01,
  FCCommandPing = 0x02,
  FCCommandCapabilities = 0x03,
  FCCommandTap = 0x10,
  FCCommandDoubleTap = 0x11,
  FCCommandLongPress = 0x12,
  FCCommandSwipe = 0x13,
  FCCommandDrag = 0x14,
  FCCommandTypeText = 0x20,
  FCCommandHome = 0x21,
  FCCommandActivateApp = 0x22,
  FCCommandTerminateApp = 0x23,
};

typedef NS_OPTIONS(uint16_t, FCFlags) {
  FCFlagNeedsAck = 1 << 0,
  FCFlagHighPriority = 1 << 1,
};

typedef NS_ENUM(uint16_t, FCStatus) {
  FCStatusOK = 0,
  FCStatusBadMagic = 1,
  FCStatusBadVersion = 2,
  FCStatusBadPayload = 3,
  FCStatusUnsupported = 4,
  FCStatusExecutionFailed = 5,
  FCStatusTooLarge = 6,
  FCStatusNotReady = 7,
  FCStatusUnauthorized = 8,
  FCStatusHandshakeRequired = 9,
  FCStatusBusy = 10,
};

#pragma pack(push, 1)
typedef struct {
  uint32_t magic;
  uint8_t version;
  uint8_t command;
  uint16_t flags;
  uint32_t requestId;
  uint32_t payloadLength;
  uint64_t clientMonotonicNanos;
} FCRequestHeader;

typedef struct {
  uint32_t magic;
  uint8_t version;
  uint8_t command;
  uint16_t status;
  uint32_t requestId;
  uint32_t payloadLength;
  uint64_t serverExecutionNanos;
} FCResponseHeader;
#pragma pack(pop)

static uint64_t FCNowNanos(void) {
  return (uint64_t)(CACurrentMediaTime() * 1000000000.0);
}

static BOOL FCReadExact(int fd, void *buffer, size_t length) {
  uint8_t *cursor = buffer;
  size_t remaining = length;
  while (remaining > 0) {
    ssize_t count = recv(fd, cursor, remaining, 0);
    if (count == 0) { return NO; }
    if (count < 0) {
      if (errno == EINTR) { continue; }
      return NO;
    }
    cursor += count;
    remaining -= (size_t)count;
  }
  return YES;
}

static BOOL FCWriteExact(int fd, const void *buffer, size_t length) {
  const uint8_t *cursor = buffer;
  size_t remaining = length;
  while (remaining > 0) {
    #ifdef MSG_NOSIGNAL
    ssize_t count = send(fd, cursor, remaining, MSG_NOSIGNAL);
#else
    ssize_t count = send(fd, cursor, remaining, 0);
#endif
    if (count < 0) {
      if (errno == EINTR) { continue; }
      return NO;
    }
    cursor += count;
    remaining -= (size_t)count;
  }
  return YES;
}

static float FCReadFloat32BE(const uint8_t *bytes) {
  uint32_t u = 0;
  memcpy(&u, bytes, sizeof(u));
  u = ntohl(u);
  float f = 0;
  memcpy(&f, &u, sizeof(f));
  return f;
}

static uint32_t FCReadUInt32BE(const uint8_t *bytes) {
  uint32_t u = 0;
  memcpy(&u, bytes, sizeof(u));
  return ntohl(u);
}

static NSData *FCJSONData(id object) {
  if (![NSJSONSerialization isValidJSONObject:object]) { return [NSData data]; }
  return [NSJSONSerialization dataWithJSONObject:object options:0 error:nil] ?: [NSData data];
}

@interface FBFastControlServer : NSObject
+ (instancetype)sharedServer;
- (void)start;
@end

@implementation FBFastControlServer {
  dispatch_queue_t _listenerQueue;
  dispatch_queue_t _commandQueue;
  int _listenFD;
  BOOL _started;
  dispatch_semaphore_t _commandSlots;
}

+ (instancetype)sharedServer {
  static FBFastControlServer *server;
  static dispatch_once_t onceToken;
  dispatch_once(&onceToken, ^{ server = [FBFastControlServer new]; });
  return server;
}

- (instancetype)init {
  self = [super init];
  if (self) {
    _listenerQueue = dispatch_queue_create("com.wda.fastcontrol.listener", DISPATCH_QUEUE_SERIAL);
    _commandQueue = dispatch_queue_create("com.wda.fastcontrol.commands", DISPATCH_QUEUE_SERIAL);
    _listenFD = -1;
    _commandSlots = dispatch_semaphore_create(32);
  }
  return self;
}

- (void)start {
  @synchronized (self) {
    if (_started) { return; }
    _started = YES;
  }
  dispatch_async(_listenerQueue, ^{ [self runListener]; });
}

- (void)runListener {
  @autoreleasepool {
    int fd = socket(AF_INET6, SOCK_STREAM, 0);
    if (fd < 0) { return; }
    int yes = 1;
    setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, sizeof(yes));
    int no = 0;
    setsockopt(fd, IPPROTO_IPV6, IPV6_V6ONLY, &no, sizeof(no));

    struct sockaddr_in6 address = {0};
    address.sin6_family = AF_INET6;
    address.sin6_port = htons(kFCDefaultPort);
    address.sin6_addr = in6addr_any;
    if (bind(fd, (struct sockaddr *)&address, sizeof(address)) != 0 || listen(fd, 4) != 0) {
      close(fd);
      return;
    }
    _listenFD = fd;

    while (true) {
      struct sockaddr_storage remote = {0};
      socklen_t remoteLength = sizeof(remote);
      int client = accept(fd, (struct sockaddr *)&remote, &remoteLength);
      if (client < 0) {
        if (errno == EINTR) { continue; }
        break;
      }
      int one = 1;
      setsockopt(client, IPPROTO_TCP, TCP_NODELAY, &one, sizeof(one));
      setsockopt(client, SOL_SOCKET, SO_KEEPALIVE, &one, sizeof(one));
#ifdef SO_NOSIGPIPE
      setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &one, sizeof(one));
#endif
      struct timeval timeout = {.tv_sec = 15, .tv_usec = 0};
      setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, &timeout, sizeof(timeout));
      [self serveClient:client];
      close(client);
    }
    close(fd);
    _listenFD = -1;
  }
}

- (void)serveClient:(int)client {
  __block BOOL authenticated = NO;
  while (true) {
    FCRequestHeader rawHeader = {0};
    if (!FCReadExact(client, &rawHeader, sizeof(rawHeader))) { return; }
    FCRequestHeader header = rawHeader;
    header.magic = ntohl(rawHeader.magic);
    header.flags = ntohs(rawHeader.flags);
    header.requestId = ntohl(rawHeader.requestId);
    header.payloadLength = ntohl(rawHeader.payloadLength);
#if __BYTE_ORDER__ == __ORDER_LITTLE_ENDIAN__
    header.clientMonotonicNanos = __builtin_bswap64(rawHeader.clientMonotonicNanos);
#endif

    if (header.magic != kFCMagic) { return; }
    if (header.version != kFCVersion) {
      [self sendResponseTo:client command:header.command requestId:header.requestId status:FCStatusBadVersion executionNanos:0 payload:nil];
      return;
    }
    if (header.payloadLength > kFCMaxPayload) {
      [self sendResponseTo:client command:header.command requestId:header.requestId status:FCStatusTooLarge executionNanos:0 payload:nil];
      return;
    }

    NSMutableData *payload = [NSMutableData dataWithLength:header.payloadLength];
    if (header.payloadLength > 0 && !FCReadExact(client, payload.mutableBytes, header.payloadLength)) { return; }

    if (header.command == FCCommandHello) {
      NSString *requiredToken = NSProcessInfo.processInfo.environment[@"WDA_FAST_CONTROL_TOKEN"] ?: @"";
      NSString *providedToken = [[NSString alloc] initWithData:payload encoding:NSUTF8StringEncoding] ?: @"";
      authenticated = requiredToken.length == 0 || [self constantTimeString:requiredToken equals:providedToken];
      NSData *helloPayload = authenticated ? FCJSONData(@{@"authenticated": @YES, @"protocol": @1}) : FCJSONData(@{@"authenticated": @NO});
      [self sendResponseTo:client command:header.command requestId:header.requestId status:(authenticated ? FCStatusOK : FCStatusUnauthorized) executionNanos:0 payload:helloPayload];
      if (!authenticated) { return; }
      continue;
    }
    if (!authenticated) {
      [self sendResponseTo:client command:header.command requestId:header.requestId status:FCStatusHandshakeRequired executionNanos:0 payload:nil];
      return;
    }

    BOOL needsAck = (header.flags & FCFlagNeedsAck) != 0;
    dispatch_time_t slotDeadline = needsAck ? dispatch_time(DISPATCH_TIME_NOW, NSEC_PER_SEC) : DISPATCH_TIME_NOW;
    if (dispatch_semaphore_wait(_commandSlots, slotDeadline) != 0) {
      if (needsAck) {
        [self sendResponseTo:client command:header.command requestId:header.requestId status:FCStatusBusy executionNanos:0 payload:nil];
      }
      continue;
    }
    dispatch_semaphore_t done = needsAck ? dispatch_semaphore_create(0) : nil;
    __block FCStatus status = FCStatusOK;
    __block NSData *responsePayload = nil;
    __block uint64_t executionNanos = 0;

    dispatch_async(_commandQueue, ^{
      uint64_t start = FCNowNanos();
      @autoreleasepool {
        @try {
          status = [self executeCommand:(FCCommand)header.command payload:payload response:&responsePayload];
        } @catch (NSException *exception) {
          status = FCStatusExecutionFailed;
          responsePayload = FCJSONData(@{@"error": exception.reason ?: @"Objective-C exception"});
        }
      }
      executionNanos = FCNowNanos() - start;
      dispatch_semaphore_signal(self->_commandSlots);
      if (done) { dispatch_semaphore_signal(done); }
    });

    if (needsAck) {
      if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 15 * NSEC_PER_SEC)) != 0) {
        [self sendResponseTo:client command:header.command requestId:header.requestId status:FCStatusExecutionFailed executionNanos:15 * NSEC_PER_SEC payload:FCJSONData(@{@"error": @"command timeout"})];
        continue;
      }
      if (![self sendResponseTo:client command:header.command requestId:header.requestId status:status executionNanos:executionNanos payload:responsePayload]) { return; }
    }
  }
}

- (FCStatus)executeCommand:(FCCommand)command payload:(NSData *)payload response:(NSData **)response {
  switch (command) {
    case FCCommandHello:
      return FCStatusOK;
    case FCCommandCapabilities: {
      FBApplication *app = [FBApplication fb_activeApplication];
      CGRect frame = app ? app.frame : UIScreen.mainScreen.bounds;
      UIInterfaceOrientation orientation = app ? app.interfaceOrientation : UIInterfaceOrientationUnknown;
      if (response) {
        *response = FCJSONData(@{
          @"protocol": @1,
          @"port": @(kFCDefaultPort),
          @"commands": @[@"tap", @"doubleTap", @"longPress", @"swipe", @"drag", @"typeText", @"home", @"activateApp", @"terminateApp"],
          @"transport": @"persistent-tcp-binary",
          @"executor": @"XCTest/WDA",
          @"screenPoints": @{@"width": @(frame.size.width), @"height": @(frame.size.height)},
          @"screenScale": @(UIScreen.mainScreen.scale),
          @"orientation": @(orientation),
          @"activeBundleId": app.bundleID ?: [NSNull null]
        });
      }
      return FCStatusOK;
    }
    case FCCommandPing:
      return FCStatusOK;
    case FCCommandTap:
      return [self performTapPayload:payload taps:1];
    case FCCommandDoubleTap:
      return [self performTapPayload:payload taps:2];
    case FCCommandLongPress:
      return [self performLongPressPayload:payload];
    case FCCommandSwipe:
    case FCCommandDrag:
      return [self performDragPayload:payload];
    case FCCommandTypeText:
      return [self performTypeTextPayload:payload response:response];
    case FCCommandHome:
      return [self performHome:response];
    case FCCommandActivateApp:
      return [self performApplicationPayload:payload terminate:NO response:response];
    case FCCommandTerminateApp:
      return [self performApplicationPayload:payload terminate:YES response:response];
  }
  return FCStatusUnsupported;
}

- (FCStatus)performTapPayload:(NSData *)payload taps:(NSUInteger)taps {
  if (payload.length != 8) { return FCStatusBadPayload; }
  const uint8_t *b = payload.bytes;
  CGPoint point = CGPointMake(FCReadFloat32BE(b), FCReadFloat32BE(b + 4));
  FBApplication *app = [FBApplication fb_activeApplication];
  if (!app) { return FCStatusNotReady; }
  UIInterfaceOrientation orientation = app.interfaceOrientation;
  __block NSError *error = nil;
  dispatch_semaphore_t sem = dispatch_semaphore_create(0);
  dispatch_async(dispatch_get_main_queue(), ^{
    XCEventGenerator *generator = [XCEventGenerator sharedGenerator];
    XCEventGeneratorHandler handler = ^(XCSynthesizedEventRecord *record, NSError *commandError) {
      error = commandError;
      dispatch_semaphore_signal(sem);
    };
    if ([generator respondsToSelector:@selector(tapAtTouchLocations:numberOfTaps:orientation:handler:)]) {
      [generator tapAtTouchLocations:@[[NSValue valueWithCGPoint:point]] numberOfTaps:taps orientation:orientation handler:handler];
    } else if (taps == 1 && [generator respondsToSelector:@selector(tapAtPoint:orientation:handler:)]) {
      [generator tapAtPoint:point orientation:orientation handler:handler];
    } else {
      XCUICoordinate *origin = [[XCUICoordinate alloc] initWithElement:app normalizedOffset:CGVectorMake(0, 0)];
      XCUICoordinate *coordinate = [[XCUICoordinate alloc] initWithCoordinate:origin pointsOffset:CGVectorMake(point.x, point.y)];
      taps == 2 ? [coordinate doubleTap] : [coordinate tap];
      dispatch_semaphore_signal(sem);
    }
  });
  if (dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, 5 * NSEC_PER_SEC)) != 0) { return FCStatusExecutionFailed; }
  return error ? FCStatusExecutionFailed : FCStatusOK;
}

- (FCStatus)performLongPressPayload:(NSData *)payload {
  if (payload.length != 12) { return FCStatusBadPayload; }
  const uint8_t *b = payload.bytes;
  CGPoint point = CGPointMake(FCReadFloat32BE(b), FCReadFloat32BE(b + 4));
  NSTimeInterval duration = MIN(10.0, MAX(0.01, (double)FCReadUInt32BE(b + 8) / 1000.0));
  FBApplication *app = [FBApplication fb_activeApplication];
  if (!app) { return FCStatusNotReady; }
  dispatch_semaphore_t sem = dispatch_semaphore_create(0);
  __block NSError *error = nil;
  dispatch_async(dispatch_get_main_queue(), ^{
    [[XCEventGenerator sharedGenerator] pressAtPoint:point forDuration:duration orientation:app.interfaceOrientation handler:^(XCSynthesizedEventRecord *record, NSError *commandError) {
      error = commandError; dispatch_semaphore_signal(sem);
    }];
  });
  if (dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, 8 * NSEC_PER_SEC)) != 0) { return FCStatusExecutionFailed; }
  return error ? FCStatusExecutionFailed : FCStatusOK;
}

- (FCStatus)performDragPayload:(NSData *)payload {
  if (payload.length != 20) { return FCStatusBadPayload; }
  const uint8_t *b = payload.bytes;
  CGPoint start = CGPointMake(FCReadFloat32BE(b), FCReadFloat32BE(b + 4));
  CGPoint end = CGPointMake(FCReadFloat32BE(b + 8), FCReadFloat32BE(b + 12));
  NSTimeInterval duration = MIN(10.0, MAX(0.01, (double)FCReadUInt32BE(b + 16) / 1000.0));
  FBApplication *app = [FBApplication fb_activeApplication];
  if (!app) { return FCStatusNotReady; }
  dispatch_semaphore_t sem = dispatch_semaphore_create(0);
  __block NSError *error = nil;
  dispatch_async(dispatch_get_main_queue(), ^{
    CGFloat dx = end.x - start.x;
    CGFloat dy = end.y - start.y;
    CGFloat distance = hypot(dx, dy);
    CGFloat velocity = MAX(1.0, distance / MAX(duration, 0.01));
    [[XCEventGenerator sharedGenerator] pressAtPoint:start forDuration:0 liftAtPoint:end velocity:velocity orientation:app.interfaceOrientation name:@"FastControlDrag" handler:^(XCSynthesizedEventRecord *record, NSError *commandError) {
      error = commandError; dispatch_semaphore_signal(sem);
    }];
  });
  if (dispatch_semaphore_wait(sem, dispatch_time(DISPATCH_TIME_NOW, MAX(5.0, duration + 3.0) * NSEC_PER_SEC)) != 0) { return FCStatusExecutionFailed; }
  return error ? FCStatusExecutionFailed : FCStatusOK;
}

- (FCStatus)performTypeTextPayload:(NSData *)payload response:(NSData **)response {
  NSString *text = [[NSString alloc] initWithData:payload encoding:NSUTF8StringEncoding];
  if (!text) { return FCStatusBadPayload; }
  __block NSError *error = nil;
  __block BOOL ok = NO;
  dispatch_sync(dispatch_get_main_queue(), ^{
    ok = [FBKeyboard typeText:text frequency:[FBConfiguration maxTypingFrequency] error:&error];
  });
  if (!ok && response) { *response = FCJSONData(@{@"error": error.localizedDescription ?: @"typing failed"}); }
  return ok ? FCStatusOK : FCStatusExecutionFailed;
}

- (FCStatus)performHome:(NSData **)response {
  XCUIDevice *device = [XCUIDevice sharedDevice];
  SEL selector = NSSelectorFromString(@"pressButton:");
  if (![device respondsToSelector:selector]) { return FCStatusUnsupported; }
  NSMethodSignature *sig = [device methodSignatureForSelector:selector];
  NSInvocation *invocation = [NSInvocation invocationWithMethodSignature:sig];
  invocation.target = device;
  invocation.selector = selector;
  NSInteger homeButton = 1; // XCUIDeviceButtonHome in XCTest private API
  [invocation setArgument:&homeButton atIndex:2];
  @try { [invocation invoke]; return FCStatusOK; }
  @catch (NSException *exception) {
    if (response) { *response = FCJSONData(@{@"error": exception.reason ?: @"home failed"}); }
    return FCStatusExecutionFailed;
  }
}

- (FCStatus)performApplicationPayload:(NSData *)payload terminate:(BOOL)terminate response:(NSData **)response {
  NSString *bundleId = [[NSString alloc] initWithData:payload encoding:NSUTF8StringEncoding];
  if (bundleId.length == 0 || bundleId.length > 512) { return FCStatusBadPayload; }
  @try {
    FBApplication *app = [[FBApplication alloc] initPrivateWithPath:nil bundleID:bundleId];
    if (terminate) {
      [app terminate];
    } else if ([app respondsToSelector:@selector(activate)]) {
      [app activate];
    } else {
      [app launch];
    }
    return FCStatusOK;
  } @catch (NSException *exception) {
    if (response) { *response = FCJSONData(@{@"error": exception.reason ?: @"application command failed"}); }
    return FCStatusExecutionFailed;
  }
}

- (BOOL)constantTimeString:(NSString *)lhs equals:(NSString *)rhs {
  NSData *a = [lhs dataUsingEncoding:NSUTF8StringEncoding] ?: [NSData data];
  NSData *b = [rhs dataUsingEncoding:NSUTF8StringEncoding] ?: [NSData data];
  NSUInteger maxLength = MAX(a.length, b.length);
  const uint8_t *ab = a.bytes; const uint8_t *bb = b.bytes;
  NSUInteger diff = (a.length ^ b.length);
  for (NSUInteger i = 0; i < maxLength; i++) {
    uint8_t av = i < a.length ? ab[i] : 0; uint8_t bv = i < b.length ? bb[i] : 0; diff |= (NSUInteger)(av ^ bv);
  }
  return diff == 0;
}

- (BOOL)sendResponseTo:(int)client command:(uint8_t)command requestId:(uint32_t)requestId status:(FCStatus)status executionNanos:(uint64_t)executionNanos payload:(NSData *)payload {
  NSData *body = payload ?: [NSData data];
  FCResponseHeader h = {0};
  h.magic = htonl(kFCMagic);
  h.version = kFCVersion;
  h.command = command;
  h.status = htons(status);
  h.requestId = htonl(requestId);
  h.payloadLength = htonl((uint32_t)body.length);
#if __BYTE_ORDER__ == __ORDER_LITTLE_ENDIAN__
  h.serverExecutionNanos = __builtin_bswap64(executionNanos);
#else
  h.serverExecutionNanos = executionNanos;
#endif
  return FCWriteExact(client, &h, sizeof(h)) && (body.length == 0 || FCWriteExact(client, body.bytes, body.length));
}

@end

__attribute__((constructor)) static void FBFastControlInstall(void) {
  dispatch_async(dispatch_get_main_queue(), ^{
    [[FBFastControlServer sharedServer] start];
  });
}

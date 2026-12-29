// Offline full-turn tests. Keys and network responses never leave the in-memory harness.
static NSData *packet(id json) {
    return [NSJSONSerialization dataWithJSONObject:json options:0 error:nil];
}
static NSData *answerPacket(NSString *text) {
    return packet(@{@"choices":@[@{@"message":@{@"content":text}}]});
}
static NSDictionary *fixtureConnection(NSString *name) {
    return @{@"provider":@"compatible",@"endpoint":[NSString stringWithFormat:@"https://%@.invalid/v1/chat/completions",name],
             @"model":name,@"name":name,@"efforts":@[@"fast",@"deep"],@"images":@"auto",
             @"instructionEffort":@"deep",@"chatEffort":@"fast"};
}
static NSString *ask(EEModel *model,NSString *purpose,BOOL picture) {
    __block BOOL done=NO;
    __block NSString *value=nil;
    model.requestPurpose=purpose;
    model.reviewQuestion=@"用户本轮问题";
    [model answer:@"用户本轮问题" application:@"私有应用名" jpeg:picture?fixtureJPEG():nil valid:^BOOL{ return YES; }
        completion:^(NSArray *answers,NSString *error){
            CHECK(!done);
            value=answers.firstObject;
            done=YES;
        }];
    waitFor(^BOOL{ return done; });
    CHECK(!model.requestPurpose && !model.reviewQuestion);
    return value;
}
static void checkCollaboration(EEModel *model) {
    CHECK([EEModel saveConnection:fixtureConnection(@"helper") key:@"helper-fixture" error:nil]);
    NSString *aux=EEModel.selectedProfile;
    CHECK([EEModel saveConnection:fixtureConnection(@"writer") key:@"writer-fixture" error:nil]);
    NSString *primary=EEModel.selectedProfile;
    CHECK(EEModel.currentEfforts.count==2 && ![EEModel.connections.description containsString:@"fixture"]);
    NSDictionary *reader=@{@"id":aux,@"model":@"eyes",@"consent":@YES,@"effort":@"fast"};
    NSDictionary *review=@{@"id":aux,@"model":@"editor",@"consent":@YES,@"includeImageDraft":@YES};
    NSDictionary *developer=@{@"id":aux,@"model":@"coder",@"consent":@YES,@"effort":@"deep"};
    NSDictionary *roles=@{@"vision":reader,@"review":review,@"team":developer};
    CHECK(![EEModel saveRoles:@{@"vision":@{@"id":aux}} error:nil]);
    CHECK([EEModel saveRoles:roles error:nil]);
    NSString *version=EEModel.collaborationIdentity;
    __block int n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        NSString *recipient=body[@"model"];
        id text=body[@"messages"][1][@"content"];
        if (++n==1) {
            CHECK([recipient isEqual:@"eyes"] && [r.URL.host isEqual:@"helper.invalid"]);
            CHECK([body[@"reasoning_effort"] isEqual:@"fast"] && [text isKindOfClass:NSArray.class]);
            checkImage(text[1][@"image_url"][@"url"]);
            CHECK(![body.description containsString:@"用户本轮问题"] && ![body.description containsString:@"私有应用名"]);
            return answerPacket(@"visual_marker");
        }
        if (n==3) {
            CHECK([recipient isEqual:@"editor"] && [r.URL.host isEqual:@"helper.invalid"]);
            CHECK([text containsString:@"用户本轮问题"] && [text containsString:@"first_draft"]);
            CHECK(![text containsString:@"visual_marker"] && ![text containsString:@"私有应用名"] && ![text containsString:@"base64"]);
            return answerPacket(@"review_note");
        }
        CHECK((n==2 || n==4) && [recipient isEqual:@"writer"] && [r.URL.host isEqual:@"writer.invalid"]);
        CHECK([text containsString:@"visual_marker"] && ![text containsString:@"base64"]);
        CHECK([body[@"reasoning_effort"] isEqual:@"deep"]);
        if (n==4) CHECK([text containsString:@"review_note"]);
        return answerPacket(n==2 ? @"{\"choices\":[\"first_draft\"]}" : @"{\"choices\":[\"revised\"]}");
    }];
    CHECK([ask(model,@"attachment",YES) isEqual:@"revised"] && n==4);
    CHECK([EEModel.selectedProfile isEqual:primary]);
    CHECK(EEModel.canAcceptPictures && EEModel.pictureRecipient.length>0);
    CHECK([EEModel saveRoles:@{@"vision":reader} error:nil]);
    for (NSNumber *failure in @[@408,@429,@502,@401]) {
        n=0;
        [EEModel testAPI:^NSData *(NSURLRequest *r) {
            ++n;
            NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
            if ([body[@"model"] isEqual:@"eyes"]) {
                [EEModel testStatus:failure.integerValue];
                return nil;
            }
            CHECK([body[@"model"] isEqual:@"writer"] && ![body.description containsString:@"base64"]);
            return answerPacket(@"{\"choices\":[\"original_writer\"]}");
        }];
        NSString *result=ask(model,@"screenshot",YES);
        BOOL retry=failure.integerValue!=401;
        CHECK(retry ? ([result isEqual:@"original_writer"] && n==2) : (!result && n==1));
        CHECK(!ask(model,@"attachment",YES) && n==(retry ? 3 : 2));
    }
    CHECK([EEModel saveRoles:roles error:nil]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        ++n;
        if ([body[@"model"] isEqual:@"editor"]) { [EEModel testStatus:503]; return nil; }
        CHECK([body[@"model"] isEqual:@"writer"]);
        return answerPacket(@"{\"choices\":[\"draft\"]}");
    }];
    CHECK([ask(model,@"ordinary",NO) isEqual:@"draft"] && n==2);
    // No per-turn opt-in: no reviewer and no forwarding to another provider.
    CHECK([ask(model,nil,NO) isEqual:@"draft"] && n==3);
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        ++n;
        CHECK([r.URL.host isEqual:@"writer.invalid"]);
        return answerPacket(@"{\"choices\":[\"Cookie: sample\"]}");
    }];
    CHECK([ask(model,@"ordinary",NO) isEqual:@"Cookie: sample"] && n==4);
    // An independent reader must never silently select Pro for a Flash owner.
    NSMutableDictionary *flash=[@{@"name":@"Flash",@"provider":@"deepseek",
        @"endpoint":@"https://api.deepseek.com/chat/completions",@"model":@"deepseek-v4-flash"} mutableCopy];
    CHECK([EEModel saveConnection:flash key:@"offline-flash" error:nil]);
    flash[@"id"]=EEModel.selectedProfile;
    CHECK(EEModel.deepSeekWriting && [EEModel saveRoles:@{@"vision":reader} error:nil]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        if (++n==1) {
            CHECK([body[@"model"] isEqual:@"eyes"]);
            return answerPacket(@"a visible button");
        }
        CHECK(n==2 && [body[@"model"] isEqual:@"deepseek-v4-flash"]);
        CHECK([body.description containsString:@"visible button"] && ![body.description containsString:@"base64"]);
        return answerPacket(@"{\"choices\":[\"ok\"]}");
    }];
    __block BOOL answered=NO;
    model.requestPurpose=@"attachment";
    [model answer:@"描述图中内容" application:@"" images:@[fixtureJPEG()] valid:^BOOL{ return YES; }
       completion:^(NSArray *rows,NSString *message) { CHECK([rows.firstObject isEqual:@"ok"]); answered=YES; }];
    waitFor(^BOOL{ return answered; });
    CHECK(n==2 && [EEModel saveRoles:@{} error:nil]);
    flash[@"images"]=@"no";
    CHECK([EEModel saveConnection:flash key:@"" error:nil] && !EEModel.deepSeekWriting);
    CHECK(!ask(model,@"attachment",YES) && n==2);
    CHECK([EEModel removeProfile:flash[@"id"]] && [EEModel selectProfile:primary]);
    // A directory can narrow the helper's capabilities without changing credentials.
    NSMutableDictionary *restricted=fixtureConnection(@"helper").mutableCopy;
    restricted[@"id"]=aux;
    restricted[@"catalog"]=@[@{@"id":@"eyes",@"images":@NO}];
    CHECK([EEModel saveConnection:restricted key:@"" error:nil] && [EEModel selectProfile:primary]);
    CHECK([EEModel.roleSettings[@"vision"][@"stale"] boolValue]);
    CHECK(!EEModel.canAcceptPictures && !EEModel.pictureRecipient.length);
    CHECK(!ask(model,@"attachment",YES) && n==2);
    CHECK([EEModel saveRoles:@{@"team":developer} error:nil]);
    CHECK(![version isEqual:EEModel.collaborationIdentity]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        id text=body[@"messages"][1][@"content"];
        ++n;
        if ([text isKindOfClass:NSArray.class]) {
            [EEModel testStatus:n==4 ? 401 : 415];
            return nil;
        }
        CHECK(n==2);
        return answerPacket(@"{\"choices\":[\"text_only\"]}");
    }];
    CHECK([ask(model,@"screenshot",YES) isEqual:@"text_only"] && n==2);
    CHECK(!ask(model,@"attachment",YES) && n==3);
    CHECK(!ask(model,@"screenshot",YES) && n==4);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        ++n;
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        CHECK([body[@"model"] isEqual:@"coder"] && [body[@"reasoning_effort"] isEqual:@"deep"]);
        return answerPacket(@"module");
    }];
    __block BOOL done=NO;
    model.requestPurpose=@"team";
    [model chat:@"模块计划" instructions:@"离线规则" jpeg:nil valid:^BOOL{ return YES; }
        completion:^(NSString *reply,NSString *error){ CHECK([reply isEqual:@"module"]); done=YES; }];
    waitFor(^BOOL{ return done; });
    NSMutableDictionary *edit=fixtureConnection(@"helper").mutableCopy;
    edit[@"id"]=aux;
    CHECK([EEModel saveConnection:edit key:@"replaced-fixture" error:nil]);
    CHECK([EEModel selectProfile:primary] && [EEModel.roleSettings[@"team"][@"stale"] boolValue]);
    CHECK(!ask(model,@"team",NO) && n==1);
    CHECK([EEModel saveRoles:@{} error:nil]);
    CHECK(!EEModel.roleSettings.count);
    __block BOOL catalog=NO;
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r){
        CHECK(!r.HTTPBody && [r.HTTPMethod isEqual:@"GET"] && [r.URL.path isEqual:@"/v1/models"]);
        if (++n==1) return packet(@{@"data":@[@{@"id":@"writer"}],@"has_more":@YES,@"last_id":@"p+q/"});
        CHECK(n==2 && [r.URL.absoluteString containsString:@"after=p%2Bq%2F"]);
        return packet(@{@"data":@[@{@"id":@"writer"},@{@"id":@"writer2"}]});
    }];
    [EEModel fetchCatalog:fixtureConnection(@"writer") key:@"test-fixture" completion:^(NSArray *rows,NSString *message){
        CHECK(rows.count==2 && !message.length); catalog=YES;
    }];
    waitFor(^BOOL{ return catalog; });
    CHECK([EEModel.selectedProfile isEqual:primary] && n==2);
    CHECK([EEModel removeProfile:aux] && [EEModel removeProfile:primary]);
    NSMutableDictionary *service=[@{@"provider":@"aioa",@"name":@"service",@"model":@"",
        @"images":@"no",@"endpoint":@"https://service.invalid/v1/responses",
        @"efforts":@[@"small",@"large"],@"instructionEffort":@"small",@"manual":@2} mutableCopy];
    CHECK([EEModel saveConnection:service key:@"service-fixture" error:nil]);
    NSString *serviceID=EEModel.selectedProfile;
    CHECK(!EEModel.apiModel.length && !EEModel.canAcceptPictures);
    NSDictionary *emptyRole=@{@"id":serviceID,@"model":@"",@"consent":@YES};
    CHECK(![EEModel saveRoles:@{@"team":emptyRole} error:nil]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        ++n;
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        CHECK(!body[@"model"] && [body[@"reasoning"][@"effort"] isEqual:@"small"]);
        CHECK([body[@"connectors"] isEqual:@[]] && !body[@"expert"]);
        return packet(@{@"status":@"completed",@"output":@[@{@"type":@"message",@"role":@"assistant",
            @"content":@[@{@"type":@"output_text",@"text":@"{\"choices\":[\"default\"]}"}]}]});
    }];
    CHECK([ask(model,nil,NO) isEqual:@"default"] && n==1);
    service[@"id"]=serviceID;
    service[@"model"]=@"another";
    service[@"images"]=@"yes";
    service[@"instructionEffort"]=@"large";
    service[@"manual"]=@0;
    CHECK([EEModel saveConnection:service key:@"" error:nil] && EEModel.canAcceptPictures);
    NSDictionary *defaultSettings=[EEModel optionsForConnection:EEModel.connections.lastObject model:@""];
    CHECK([defaultSettings[@"images"] isEqual:@"no"] && [defaultSettings[@"manual"] isEqual:@2] &&
          [defaultSettings[@"instructionEffort"] isEqual:@"small"] && !defaultSettings[@"provider"]);
    [service addEntriesFromDictionary:defaultSettings];
    CHECK([EEModel saveConnection:service key:@"" error:nil] && !EEModel.canAcceptPictures);
    NSDictionary *other=[EEModel optionsForConnection:EEModel.connections.lastObject model:@"another"];
    CHECK([other[@"images"] isEqual:@"yes"] && [other[@"instructionEffort"] isEqual:@"large"]);
    CHECK([EEModel removeProfile:serviceID]);
    [EEModel testAPI:nil];
    puts("Model manager, per-turn permissions, role revocation, directory and image fallback passed.");
}

import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TranslateModule, TranslateService } from '@ngx-translate/core';
import { of } from 'rxjs';
import { AssistantComponent } from './assistant.component';
import { GroceryService } from '../shared/services/grocery.service';
import { UserService } from '../shared/services/user.service';
import { ConfigService } from '../shared/utils/config.service';
import en from '../../assets/i18n/en.json';
import da from '../../assets/i18n/da.json';

describe('Assistant consent and review', () => {
    const api = '/assistant';
    const draft = crypto.randomUUID();
    let fixture:ComponentFixture<AssistantComponent>;
    let http:HttpTestingController;
    let owner:string;
    const sync = { known:true, pending:0, storageError:false, status:'saved' };
    function open(params:Record<string,string>, language:'en'|'da'='en') {
        owner = 'first';
        TestBed.configureTestingModule({
            imports:[AssistantComponent, TranslateModule.forRoot()],
            providers:[provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
                { provide:ActivatedRoute, useValue:{snapshot:{queryParamMap:convertToParamMap(params)}} },
                { provide:ConfigService, useValue:{getApiURI:()=>''} },
                { provide:UserService, useValue:{groceryOwner:()=>owner, authStatus$:of(true)} },
                { provide:GroceryService, useValue:{sync, changed:of(undefined), refresh:jasmine.createSpy()} }]
        });
        http = TestBed.inject(HttpTestingController);
        const t = TestBed.inject(TranslateService);
        t.setTranslation(language,language === 'da' ? da : en);
        t.use(language);
        fixture = TestBed.createComponent(AssistantComponent);
        spyOnProperty(fixture.componentInstance,'framed').and.returnValue(false);
        fixture.detectChanges();
        return fixture.componentInstance;
    }
    afterEach(() => { http.verify(); fixture.destroy(); sync.pending = 0; });

    it('requires an opt-in, displays the private Sunday link and clears email on opt-out', () => {
        const c = open({});
        http.expectOne(api).flush({weeklyEnabled:true,emailEnabled:true,weeklyDraft:draft});
        fixture.detectChanges();
        expect(c.targets.weekly).toBeFalse();
        expect(fixture.nativeElement.querySelector('[role=status] a').getAttribute('href')).toBe('/assistant?draft='+draft);
        c.targets.notify = true;
        c.save();
        const req = http.expectOne(api + '/preferences');
        expect(req.request.body.notify).toBeFalse();
        req.flush(null);
        expect(c.status?.weeklyDraft).toBeUndefined();
    });

    it('displays the server renewal cap during consent', () => {
        open({request:'pending'});
        http.expectOne(api + '?request=pending').flush({requested:['offline_access'],renewalDays:23});
        fixture.detectChanges();
        expect(fixture.nativeElement.textContent).toContain('23 days');
    });

    it('shows only requested permissions in Danish and does not consent on open', () => {
        open({request:'pending'},'da');
        http.expectOne(api + '?request=pending').flush({requested:['pantry.read'], username:'demo', client:'sample'});
        fixture.detectChanges();
        expect(fixture.nativeElement.textContent).toContain(da.assistant.pantry_read);
        expect(fixture.nativeElement.textContent).not.toContain(da.assistant.foodplan_write);
        http.expectNone(api + '/consent');
    });

    it('waits for synchronization and a separate replacement decision before approving the exact version', () => {
        const c = open({draft});
        http.expectOne(api).flush({});
        const path = api + '/draft/' + draft;
        http.expectOne(path).flush({version:'v1', replace:true, start:'2027-01-04', days:[],
            changes:{current:[],previous:[],old:[],needs:[]}, report:{targets:{budget:460},missing:[]}});
        fixture.detectChanges();
        c.decide(true);
        http.expectNone(path + '/save');
        c.replace = true;
        sync.pending = 1;
        c.decide(true);
        http.expectNone(path + '/save');
        sync.pending = 0;
        c.decide(true);
        const req = http.expectOne(path + '/save');
        expect(req.request.body).toEqual({version:'v1', approve:true, replace:true});
        req.flush({saved:true});
        expect(TestBed.inject(GroceryService).refresh).toHaveBeenCalled();
        fixture.detectChanges();
        expect(fixture.nativeElement.textContent).toContain(en.assistant.approved);
    });

    for (const language of ['en','da'] as const) {
        it('distinguishes partial and complete checkout estimates in ' + language, () => {
            const c = open({draft},language);
            const labels = (language === 'da' ? da : en).assistant;
            http.expectOne(api).flush({});
            http.expectOne(api + '/draft/' + draft).flush({version:'v1',replace:false,start:'2027-01-04',days:[],
                changes:{current:[],previous:[],old:[],needs:[]},report:{targets:{budget:460},checkout:null,
                missing:['Pasta','Apples'],pricedSubtotal:311.6,providers:[{provider:'catalogue',status:'timeout'}]}});
            fixture.detectChanges();
            const el = fixture.nativeElement;
            expect(el.querySelector('.plan-summary').textContent).toContain(labels.subtotal);
            expect(el.textContent).toContain(language === 'da' ? '311,60' : '311.60');
            expect(el.querySelector('.coverage').textContent).toContain(language === 'da' ? 'Æbler' : 'Apples');
            expect(el.textContent).not.toContain(labels.checkout);
            Object.assign(c.draft!.report,{checkout:412.55,missing:[],meetsTargets:true});
            fixture.changeDetectorRef.markForCheck();
            fixture.detectChanges();
            expect(el.querySelector('.plan-summary').textContent).toContain(labels.checkout);
            expect(el.textContent).toContain(language === 'da' ? '412,55' : '412.55');
            expect(el.querySelector('.coverage')).toBeNull();
        });
    }

    it('does not save settings when the signed-in account changes', () => {
        const c = open({});
        http.expectOne(api).flush({});
        fixture.detectChanges();
        owner = 'second';
        c.save();
        http.expectNone(api + '/preferences');
        expect(c.status).toBeUndefined();
    });
});

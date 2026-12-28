import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { JwtHelperService } from '@auth0/angular-jwt';
import { ConfigService } from '../utils/config.service';
import { sessionInterceptor } from './session.interceptor';
import { UserService } from './user.service';

describe('API session', () => {
  const api = 'https://api.example.invalid';
  const list = 'recipehub-grocery-v2:account-a';
  const keys = ['authToken', 'userId', 'userName', 'email', 'recipehub-reauth', list];
  let saved: (string | null)[];
  let http: HttpClient;
  let requests: HttpTestingController;

  beforeEach(() => {
    saved = keys.map(key => localStorage.getItem(key));
    keys.forEach(key => localStorage.removeItem(key));
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(withInterceptors([sessionInterceptor])), provideHttpClientTesting(),
      { provide: ConfigService, useValue: { getApiURI: () => api } },
      { provide: JwtHelperService, useValue: new JwtHelperService() }, UserService
    ] });
    http = TestBed.inject(HttpClient);
    requests = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    keys.forEach((key, index) => {
      const value = saved[index];
      if (value === null) localStorage.removeItem(key);
      else localStorage.setItem(key, value);
    });
    requests.verify();
  });

  it('rejects stale bound writes before dispatch and suppresses late successes on a replacement login', () => {
    localStorage.setItem('authToken','first');
    const url = api + '/grocery/preferences';
    const calls: number[] = [];
    const submit = http.put(url, {}, {headers: {Authorization:'Bearer first'}});
    const observer = {next: () => fail('stale result'), error: (e: any) => calls.push(e.status)};
    submit.subscribe(observer);
    const old = requests.expectOne(url);
    localStorage.setItem('authToken','replacement');
    submit.subscribe(observer);
    requests.expectNone(url);
    old.flush({label:'private'});
    expect(calls).toEqual([409,409]);
    expect(localStorage.getItem('authToken')).toBe('replacement');
  });

  it('removes explicitly bound credentials at a foreign origin', () => {
    const url = 'https://other.invalid';
    http.get(url,{headers:{Authorization:'Bearer private'}}).subscribe();
    const call = requests.expectOne(url);
    expect(call.request.headers.has('Authorization')).toBeFalse();
    call.flush({});
  });

  it('uses the latest login and ignores a late 401 from the previous account', () => {
    TestBed.inject(UserService);
    localStorage.setItem(list, 'original');
    function send(token: string) {
      localStorage.setItem('authToken', token);
      http.get(api + '/account/get').subscribe({ error: () => {} });
      const call = requests.expectOne(api + '/account/get');
      expect(call.request.headers.get('Authorization')).toBe('Bearer ' + token);
      return call;
    }
    const a = send('first');
    const b = send('second');
    a.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(localStorage.getItem('authToken')).toBe('second');
    b.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(localStorage.getItem('authToken')).toBeNull();
    expect(TestBed.inject(UserService).groceryOwner()).toBeNull();
    expect(localStorage.getItem(list)).toBe('original');
  });

  it('revokes an expired session even when storage cannot write the reauthentication marker', () => {
    const users = TestBed.inject(UserService);
    localStorage.setItem('authToken', 'expired');
    localStorage.setItem(list, 'original');
    spyOn(Storage.prototype, 'setItem').and.throwError('QuotaExceededError');
    users.logout(true);
    expect(localStorage.getItem('authToken')).toBeNull();
    expect(users.groceryOwner()).toBeNull();
    expect(localStorage.getItem(list)).toBe('original');
  });

  it('sends no bearer to other origins, login or registration', () => {
    localStorage.setItem('authToken', 'private');
    for (const url of [api + '.other.invalid/path', api + '/auth/login', api + '/account/create']) {
      http.post(url, {}).subscribe();
      const request = requests.expectOne(url);
      expect(request.request.headers.has('Authorization')).toBeFalse();
      request.flush({});
    }
  });

  it('discards malformed, legacy, mismatched and expired sessions without deleting groceries', () => {
    localStorage.setItem('userId', 'account-a');
    localStorage.setItem(list, 'original');
    localStorage.setItem('authToken', 'malformed');
    const users = TestBed.inject(UserService);
    expect(localStorage.getItem('authToken')).toBeNull();
    localStorage.setItem('userId', 'account-a');
    const exp = Math.floor(Date.now() / 1000) + 3600;
    for (const claims of [{ exp }, { sub: 'account-b', exp }, { sub: 'account-a' }, { sub: 'account-a', exp: 1 }]) {
      localStorage.setItem('authToken', 'e30.' + btoa(JSON.stringify(claims)) + '.signature');
      expect(users.isAuthenticated()).toBeFalse();
    }
    localStorage.setItem('authToken', 'e30.' + btoa(JSON.stringify({ sub: 'account-a', exp })) + '.signature');
    expect(users.isAuthenticated()).toBeTrue();
    expect(localStorage.getItem(list)).toBe('original');
  });
});

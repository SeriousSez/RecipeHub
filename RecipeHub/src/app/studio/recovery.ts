import { Website } from './site';

export interface Recovery { version:string; saved:number; document:Website; active:string }

// Distinct editor keys keep concurrent tabs from overwriting one another's unsaved work.
export class RecoveryStore {
  readonly prefix:string;
  readonly key:string;
  constructor(account:string, private storage:Storage) {
    this.prefix='recipehub:studio:2:'+account+':';
    this.key=this.prefix+crypto.randomUUID();
  }
  write(version:string,document:Website,active:string){
    this.storage.setItem(this.key,JSON.stringify({version,document,active,saved:Date.now()}));
  }
  remove(key=this.key){ if(key.startsWith(this.prefix)) this.storage.removeItem(key); }
  latest(){
    const entries:{key:string;value:Recovery}[]=[];
    for (let i=0;i<this.storage.length;i++){
      const key=this.storage.key(i);
      if(!key?.startsWith(this.prefix)) continue;
      try {
        const value:Recovery=JSON.parse(this.storage.getItem(key)!);
        if(value?.document?.schemaVersion===2 && value.document.pages?.length && value.version)
          entries.push({key,value});
      } catch { /* Leave corrupt entries untouched. */ }
    }
    return entries.sort((a,b)=>b.value.saved-a.value.saved)[0];
  }
}

-- A search asks for what a place is besides its category, such as a speakeasy. Few places have a feature, so this index
-- finds them faster than the one of the area.
create index place_features on catalog.place using gin ((facts #> '{features,value}') jsonb_path_ops)
  where facts ? 'features' and merged_into is null and not withdrawn;
